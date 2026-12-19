#![allow(non_snake_case)]
//! Windows 资源管理器 `.ab` 缩略图 COM 扩展（`IThumbnailProvider` + `IInitializeWithStream`）。
//! 不内置注册表写入逻辑，通过 MSIX/AppxManifest.xml 声明式注册。

use std::sync::Arc;

use ab_core::load_thumbnail_from_bytes;

/// Release 版 COM Class ID（需与 Packaging/Base/AppxManifest.xml 保持一致）
pub const CLSID_RELEASE_STR: &str = "DD474801-BDCB-4A67-BE91-58A464FFF236";
/// Canary 版 COM Class ID（需与 Packaging/Build.ps1 修补后的 Manifest 保持一致）
pub const CLSID_CANARY_STR: &str = "FD47E99D-804D-4401-A2C4-29B19164CB9A";

/// 读取 IStream 时的最大字节限制（防止异常大文件拖垮缩略图宿主进程）
pub const MAX_STREAM_BYTES: u64 = 256 * 1024 * 1024;

/// 从 AssetBundle 字节流提取缩略图并转换为预乘 Alpha 的 BGRA8 缓冲（匹配 Windows `WTSAT_ARGB`）
pub fn thumbnail_premul_bgra(bytes: Arc<[u8]>, max_size: u32) -> Option<(u32, u32, Vec<u8>)> {
    if max_size == 0 {
        return None;
    }
    let probe = load_thumbnail_from_bytes("stream.ab", bytes, max_size).ok()?;
    let img = probe.thumbnail?;
    let mut bgra = Vec::with_capacity(img.rgba.len());
    for px in img.rgba.chunks_exact(4) {
        let a = px[3] as u32;
        let pm = |c: u8| ((c as u32 * a + 127) / 255) as u8;
        bgra.push(pm(px[2]));
        bgra.push(pm(px[1]));
        bgra.push(pm(px[0]));
        bgra.push(px[3]);
    }
    Some((img.width, img.height, bgra))
}

#[cfg(windows)]
mod com {
    use std::cell::RefCell;
    use std::ffi::c_void;
    use std::sync::Arc;
    use std::sync::atomic::{AtomicI32, Ordering};

    use windows::Win32::Foundation::{
        CLASS_E_CLASSNOTAVAILABLE, CLASS_E_NOAGGREGATION, E_FAIL, E_POINTER, S_FALSE, S_OK,
    };
    use windows::Win32::Graphics::Gdi::{
        BI_RGB, BITMAPINFO, BITMAPINFOHEADER, CreateDIBSection, DIB_RGB_COLORS, HBITMAP,
    };
    use windows::Win32::System::Com::{
        IClassFactory, IClassFactory_Impl, IStream, STATFLAG_NONAME, STATSTG,
    };
    use windows::Win32::UI::Shell::PropertiesSystem::{
        IInitializeWithStream, IInitializeWithStream_Impl,
    };
    use windows::Win32::UI::Shell::{
        IThumbnailProvider, IThumbnailProvider_Impl, WTS_ALPHATYPE, WTSAT_ARGB,
    };
    use windows::core::{BOOL, GUID, HRESULT, IUnknown, Interface, Ref, implement};

    const CLSID_RELEASE: GUID = GUID::from_u128(0xDD474801_BDCB_4A67_BE91_58A464FFF236);
    const CLSID_CANARY: GUID = GUID::from_u128(0xFD47E99D_804D_4401_A2C4_29B19164CB9A);

    static LIVE_OBJECTS: AtomicI32 = AtomicI32::new(0);
    static SERVER_LOCKS: AtomicI32 = AtomicI32::new(0);

    #[implement(IThumbnailProvider, IInitializeWithStream)]
    struct Provider {
        data: RefCell<Option<Arc<[u8]>>>,
    }

    impl Provider {
        fn new() -> Self {
            LIVE_OBJECTS.fetch_add(1, Ordering::SeqCst);
            Self {
                data: RefCell::new(None),
            }
        }
    }

    impl Drop for Provider {
        fn drop(&mut self) {
            LIVE_OBJECTS.fetch_sub(1, Ordering::SeqCst);
        }
    }

    fn read_stream_bytes(stream: &IStream) -> windows::core::Result<Vec<u8>> {
        let mut stat = STATSTG::default();
        unsafe { stream.Stat(&mut stat, STATFLAG_NONAME)? };
        if stat.cbSize > super::MAX_STREAM_BYTES {
            return Err(E_FAIL.into());
        }

        let mut out = Vec::with_capacity(stat.cbSize as usize);
        let mut buf = vec![0u8; 64 * 1024];
        loop {
            let mut read = 0u32;
            let hr = unsafe { stream.Read(buf.as_mut_ptr().cast(), buf.len() as u32, Some(&mut read)) };
            if hr.is_err() {
                return Err(hr.into());
            }
            if read == 0 {
                break;
            }
            out.extend_from_slice(&buf[..read as usize]);
            if out.len() as u64 > super::MAX_STREAM_BYTES {
                return Err(E_FAIL.into());
            }
        }
        Ok(out)
    }

    impl IInitializeWithStream_Impl for Provider_Impl {
        fn Initialize(
            &self,
            pstream: Ref<'_, IStream>,
            _grfmode: u32,
        ) -> windows::core::Result<()> {
            let bytes = read_stream_bytes(pstream.ok()?)?;
            *self.data.borrow_mut() = Some(bytes.into());
            Ok(())
        }
    }

    impl IThumbnailProvider_Impl for Provider_Impl {
        fn GetThumbnail(
            &self,
            cx: u32,
            phbmp: *mut HBITMAP,
            pdwalpha: *mut WTS_ALPHATYPE,
        ) -> windows::core::Result<()> {
            if phbmp.is_null() || pdwalpha.is_null() {
                return Err(E_POINTER.into());
            }
            let bytes = self
                .data
                .borrow()
                .clone()
                .ok_or_else(|| windows::core::Error::from(E_FAIL))?;

            let (w, h, bgra) = std::panic::catch_unwind(|| super::thumbnail_premul_bgra(bytes, cx))
                .ok()
                .flatten()
                .ok_or_else(|| windows::core::Error::from(E_FAIL))?;

            let expected_len = (w as usize)
                .checked_mul(h as usize)
                .and_then(|n| n.checked_mul(4));
            if w == 0 || h == 0 || expected_len != Some(bgra.len()) {
                return Err(E_FAIL.into());
            }

            let info = BITMAPINFO {
                bmiHeader: BITMAPINFOHEADER {
                    biSize: std::mem::size_of::<BITMAPINFOHEADER>() as u32,
                    biWidth: w as i32,
                    // 负高度表示自顶向下 DIB 行序，与 bgra 数据一致
                    biHeight: -(h as i32),
                    biPlanes: 1,
                    biBitCount: 32,
                    biCompression: BI_RGB.0,
                    ..Default::default()
                },
                ..Default::default()
            };

            let mut bits: *mut c_void = std::ptr::null_mut();
            let hbmp =
                unsafe { CreateDIBSection(None, &info, DIB_RGB_COLORS, &mut bits, None, 0)? };
            if bits.is_null() {
                return Err(E_FAIL.into());
            }

            let dst = unsafe { std::slice::from_raw_parts_mut(bits.cast::<u8>(), bgra.len()) };
            dst.copy_from_slice(&bgra);

            unsafe {
                *phbmp = hbmp;
                *pdwalpha = WTSAT_ARGB;
            }
            Ok(())
        }
    }

    #[implement(IClassFactory)]
    struct Factory;

    impl Factory {
        fn new() -> Self {
            LIVE_OBJECTS.fetch_add(1, Ordering::SeqCst);
            Self
        }
    }

    impl Drop for Factory {
        fn drop(&mut self) {
            LIVE_OBJECTS.fetch_sub(1, Ordering::SeqCst);
        }
    }

    impl IClassFactory_Impl for Factory_Impl {
        fn CreateInstance(
            &self,
            punkouter: Ref<'_, IUnknown>,
            riid: *const GUID,
            ppvobject: *mut *mut c_void,
        ) -> windows::core::Result<()> {
            if ppvobject.is_null() || riid.is_null() {
                return Err(E_POINTER.into());
            }
            unsafe { *ppvobject = std::ptr::null_mut() };
            if !punkouter.is_null() {
                return Err(CLASS_E_NOAGGREGATION.into());
            }
            let unknown: IUnknown = Provider::new().into();
            unsafe { unknown.query(&*riid, ppvobject).ok() }
        }

        fn LockServer(&self, flock: BOOL) -> windows::core::Result<()> {
            if flock.as_bool() {
                SERVER_LOCKS.fetch_add(1, Ordering::SeqCst);
            } else {
                // 避免异常配对调用导致计数下溢
                let _ = SERVER_LOCKS.fetch_update(Ordering::SeqCst, Ordering::SeqCst, |v| {
                    Some((v - 1).max(0))
                });
            }
            Ok(())
        }
    }

    #[unsafe(no_mangle)]
    pub unsafe extern "system" fn DllGetClassObject(
        rclsid: *const GUID,
        riid: *const GUID,
        ppv: *mut *mut c_void,
    ) -> HRESULT {
        if rclsid.is_null() || riid.is_null() || ppv.is_null() {
            return E_POINTER;
        }
        unsafe { *ppv = std::ptr::null_mut() };
        let clsid = unsafe { *rclsid };
        if clsid != CLSID_RELEASE && clsid != CLSID_CANARY {
            return CLASS_E_CLASSNOTAVAILABLE;
        }
        let factory: IClassFactory = Factory::new().into();
        unsafe { factory.query(&*riid, ppv) }
    }

    #[unsafe(no_mangle)]
    pub extern "system" fn DllCanUnloadNow() -> HRESULT {
        if LIVE_OBJECTS.load(Ordering::SeqCst) == 0 && SERVER_LOCKS.load(Ordering::SeqCst) <= 0 {
            S_OK
        } else {
            S_FALSE
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::PathBuf;

    #[test]
    #[ignore = "需要设置 AB_SAMPLE_DIR 指向 AssetBundleImages 目录"]
    fn generates_premul_bgra_thumbnail() {
        let root = std::env::var_os("AB_SAMPLE_DIR")
            .expect("请设置环境变量 AB_SAMPLE_DIR 指向 AssetBundleImages 目录");
        let sample = PathBuf::from(root).join("jacket/ui_jacket_000008.ab");
        let bytes: Arc<[u8]> = std::fs::read(&sample).unwrap().into();
        let (w, h, bgra) = thumbnail_premul_bgra(bytes, 128).expect("应成功生成 BGRA 缩略图");
        assert_eq!((w, h), (128, 128));
        assert_eq!(bgra.len(), 128 * 128 * 4);
    }
}
