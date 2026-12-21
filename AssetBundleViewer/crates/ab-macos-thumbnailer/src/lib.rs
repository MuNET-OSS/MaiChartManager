//! macOS Finder Quick Look 缩略图扩展（`QLThumbnailProvider`）使用的 Rust C ABI 静态库。
//!
//! 从 Unity AssetBundle 文件中提取首张 Texture2D 并输出预乘 Alpha 的 RGBA8 像素缓冲，
//! 供 Swift 侧 `QLThumbnailProvider` 构造 `CGImage` 并渲染到 Finder 缩略图上下文。

use std::ffi::{CStr, c_char};
use std::fs::File;
use std::io::Read;
use std::path::Path;
use std::sync::Arc;

use ab_core::{load_thumbnail_from_bytes, straight_to_premul};

/// 读取文件时的最大字节限制（零拷贝直读 `Arc<[u8]>`，峰值内存仅 1 倍文件大小；macOS Quick Look 扩展进程内存受限，控制在 64 MiB 内）
pub const MAX_FILE_BYTES: u64 = 64 * 1024 * 1024;

/// 跨 FFI 传递的缩略图像素缓冲（预乘 Alpha RGBA8，自顶向下行序）
#[repr(C)]
pub struct AbThumbnailBuffer {
    pub width: u32,
    pub height: u32,
    pub is_alpha8: bool,
    pub data: *mut u8,
    pub len: usize,
}

/// 从路径单次打开并按上限读取 AssetBundle，将首张 Texture2D 转为预乘 Alpha 的 RGBA8 像素缓冲。
pub fn thumbnail_premul_rgba(path: &Path, max_size: u32) -> Option<(u32, u32, bool, Vec<u8>)> {
    if max_size == 0 {
        return None;
    }
    let mut file = File::open(path).ok()?;
    let meta = file.metadata().ok()?;
    let file_len = meta.len();
    if !meta.is_file() || file_len == 0 || file_len > MAX_FILE_BYTES {
        return None;
    }
    let len = usize::try_from(file_len).ok()?;

    let mut storage = Arc::<[u8]>::new_zeroed_slice(len);
    {
        let uninit_slice = Arc::get_mut(&mut storage)?;
        // SAFETY: `Arc::new_zeroed_slice` 已零初始化全部 `len` 字节，
        // 且 `MaybeUninit<u8>` 与 `u8` 具有相同的内存布局。
        let dst = unsafe {
            std::slice::from_raw_parts_mut(uninit_slice.as_mut_ptr().cast::<u8>(), len)
        };
        file.read_exact(dst).ok()?;
    }
    // 尝试再读 1 字节，确认文件在检查后未被并发追加增长
    let mut extra = [0u8; 1];
    match file.read_exact(&mut extra) {
        Err(e) if e.kind() == std::io::ErrorKind::UnexpectedEof => {}
        _ => return None,
    }
    // SAFETY: `new_zeroed_slice` 已零初始化全部字节，且 `read_exact` 已完整写入文件内容。
    let bytes: Arc<[u8]> = unsafe { storage.assume_init() };

    let display_name = path
        .file_name()
        .and_then(|n| n.to_str())
        .unwrap_or("bundle.ab");
    let probe = load_thumbnail_from_bytes(display_name, bytes, max_size).ok()?;
    let img = probe.thumbnail?;
    let expected_len = (img.width as usize)
        .checked_mul(img.height as usize)
        .and_then(|n| n.checked_mul(4))?;
    if img.width == 0 || img.height == 0 || img.rgba.len() != expected_len {
        return None;
    }
    let premul = straight_to_premul(&img.rgba);
    Some((img.width, img.height, probe.is_alpha8, premul))
}

/// 从 UTF-8 路径生成缩略图并写入 `out`。
///
/// 成功返回 `true`，调用方负责用 [`ab_thumbnail_free`] 释放 `out.data`。
/// 任何错误或 panic 均被捕获并返回 `false`，不会导致 Quick Look 宿主进程崩溃。
///
/// # Safety
/// - `path_utf8` 必须指向有效的以 NUL 结尾的 UTF-8 C 字符串。
/// - `out` 必须指向可写的 `AbThumbnailBuffer`。
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ab_thumbnail_from_path(
    path_utf8: *const c_char,
    max_size: u32,
    out: *mut AbThumbnailBuffer,
) -> bool {
    if path_utf8.is_null() || out.is_null() || max_size == 0 {
        return false;
    }
    let result = std::panic::catch_unwind(|| {
        let c_str = unsafe { CStr::from_ptr(path_utf8) };
        let path_str = c_str.to_str().ok()?;
        thumbnail_premul_rgba(Path::new(path_str), max_size)
    });

    let Ok(Some((width, height, is_alpha8, premul))) = result else {
        return false;
    };

    let boxed = premul.into_boxed_slice();
    let len = boxed.len();
    let data = Box::into_raw(boxed).cast::<u8>();

    unsafe {
        *out = AbThumbnailBuffer {
            width,
            height,
            is_alpha8,
            data,
            len,
        };
    }
    true
}

/// 释放由 [`ab_thumbnail_from_path`] 分配的像素缓冲。
///
/// # Safety
/// `buf.data` 和 `buf.len` 必须来自一次成功的 `ab_thumbnail_from_path` 调用，且仅释放一次。
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ab_thumbnail_free(buf: AbThumbnailBuffer) {
    if buf.data.is_null() || buf.len == 0 {
        return;
    }
    let slice_ptr = std::ptr::slice_from_raw_parts_mut(buf.data, buf.len);
    unsafe {
        drop(Box::from_raw(slice_ptr));
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;
    use std::path::PathBuf;

    #[test]
    fn ffi_handles_null_and_missing_files_safely() {
        let mut out = AbThumbnailBuffer {
            width: 0,
            height: 0,
            is_alpha8: false,
            data: std::ptr::null_mut(),
            len: 0,
        };
        unsafe {
            assert!(!ab_thumbnail_from_path(std::ptr::null(), 128, &mut out));
            let missing = CString::new("/nonexistent/path/sample.ab").unwrap();
            assert!(!ab_thumbnail_from_path(missing.as_ptr(), 128, &mut out));
            assert!(!ab_thumbnail_from_path(missing.as_ptr(), 0, &mut out));
            assert!(!ab_thumbnail_from_path(missing.as_ptr(), 128, std::ptr::null_mut()));
            ab_thumbnail_free(out);
        }
    }

    #[test]
    #[ignore = "需要设置 AB_SAMPLE_DIR 指向 AssetBundleImages 目录"]
    fn ffi_generates_and_frees_premul_rgba_thumbnail() {
        let root = std::env::var_os("AB_SAMPLE_DIR")
            .expect("请设置环境变量 AB_SAMPLE_DIR 指向 AssetBundleImages 目录");
        let sample = PathBuf::from(root).join("jacket/ui_jacket_000144.ab");
        let c_path = CString::new(sample.to_str().expect("sample path should be UTF-8")).unwrap();
        let mut out = AbThumbnailBuffer {
            width: 0,
            height: 0,
            is_alpha8: false,
            data: std::ptr::null_mut(),
            len: 0,
        };
        unsafe {
            assert!(ab_thumbnail_from_path(c_path.as_ptr(), 128, &mut out));
            assert_eq!((out.width, out.height), (128, 128));
            assert!(!out.data.is_null());
            assert_eq!(out.len, 128 * 128 * 4);
            ab_thumbnail_free(out);
        }
    }
}
