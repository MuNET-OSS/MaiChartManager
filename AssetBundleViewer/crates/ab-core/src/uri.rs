use std::ffi::OsStr;
use std::path::PathBuf;

/// 将命令行参数或 `file://` URI 解析为本地文件路径（支持 Unix 非 UTF-8 路径和 Windows 盘符 URI）
pub fn parse_input_path(arg: &OsStr) -> PathBuf {
    #[cfg(unix)]
    {
        use std::ffi::OsString;
        use std::os::unix::ffi::{OsStrExt, OsStringExt};

        let bytes = arg.as_bytes();
        if let Some(rest) = bytes.strip_prefix(b"file://") {
            let path_part = rest.strip_prefix(b"localhost").unwrap_or(rest);
            if !path_part.starts_with(b"/") {
                return PathBuf::from(arg);
            }
            let decoded = percent_decode_bytes(path_part);
            PathBuf::from(OsString::from_vec(decoded))
        } else {
            PathBuf::from(arg)
        }
    }
    #[cfg(windows)]
    {
        let Some(s) = arg.to_str() else {
            return PathBuf::from(arg);
        };
        if let Some(rest) = s.strip_prefix("file://") {
            decode_file_uri_windows(rest)
        } else {
            PathBuf::from(arg)
        }
    }
    #[cfg(not(any(unix, windows)))]
    {
        let Some(s) = arg.to_str() else {
            return PathBuf::from(arg);
        };
        if let Some(rest) = s.strip_prefix("file://") {
            let path_part = rest.strip_prefix("localhost").unwrap_or(rest);
            let decoded = percent_decode_bytes(path_part.as_bytes());
            PathBuf::from(String::from_utf8_lossy(&decoded).into_owned())
        } else {
            PathBuf::from(arg)
        }
    }
}

/// 解析 Windows `file://` 前缀后的 URI 部分（拆出来便于在非 Windows 平台单测）
#[cfg(any(windows, test))]
fn decode_file_uri_windows(rest: &str) -> PathBuf {
    let stripped_host = rest.strip_prefix("localhost").unwrap_or(rest);
    let decoded_bytes = percent_decode_bytes(stripped_host.as_bytes());
    let decoded = String::from_utf8_lossy(&decoded_bytes);

    if is_windows_drive_with_leading_slash(&decoded) {
        // file:///C:/... 去掉多余前导 '/'，并统一为反斜杠分隔
        let without_slash = &decoded[1..];
        PathBuf::from(without_slash.replace('/', "\\"))
    } else if !stripped_host.starts_with('/') && !decoded.is_empty() {
        // UNC 路径：file://server/share/... -> \\server\share\...
        PathBuf::from(format!("\\\\{}", decoded.replace('/', "\\")))
    } else {
        PathBuf::from(decoded.into_owned())
    }
}

#[cfg(any(windows, test))]
fn is_windows_drive_with_leading_slash(s: &str) -> bool {
    let bytes = s.as_bytes();
    bytes.len() >= 3
        && bytes[0] == b'/'
        && bytes[1].is_ascii_alphabetic()
        && bytes[2] == b':'
}

fn percent_decode_bytes(bytes: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] == b'%' && i + 2 < bytes.len() {
            if let (Some(h), Some(l)) = (hex_val(bytes[i + 1]), hex_val(bytes[i + 2])) {
                out.push((h << 4) | l);
                i += 3;
                continue;
            }
        }
        out.push(bytes[i]);
        i += 1;
    }
    out
}

fn hex_val(b: u8) -> Option<u8> {
    match b {
        b'0'..=b'9' => Some(b - b'0'),
        b'a'..=b'f' => Some(b - b'a' + 10),
        b'A'..=b'F' => Some(b - b'A' + 10),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    #[cfg(unix)]
    fn unix_file_uri_and_raw_bytes() {
        use std::ffi::OsString;
        use std::os::unix::ffi::{OsStrExt, OsStringExt};

        assert_eq!(
            parse_input_path(OsStr::new("file:///tmp/hello%20world/a.ab")),
            PathBuf::from("/tmp/hello world/a.ab")
        );
        assert_eq!(
            parse_input_path(OsStr::new("file://localhost/tmp/test.ab")),
            PathBuf::from("/tmp/test.ab")
        );

        let raw_uri = OsStr::from_bytes(b"file:///tmp/%FF%FE.ab");
        let parsed = parse_input_path(raw_uri);
        assert_eq!(
            parsed,
            PathBuf::from(OsString::from_vec(b"/tmp/\xFF\xFE.ab".to_vec()))
        );
    }

    #[test]
    fn windows_file_uri_strips_leading_slash_and_handles_unc() {
        assert_eq!(
            decode_file_uri_windows("/C:/dir/a%20b.ab"),
            PathBuf::from(r"C:\dir\a b.ab")
        );
        assert_eq!(
            decode_file_uri_windows("localhost/D:/test.ab"),
            PathBuf::from(r"D:\test.ab")
        );
        assert_eq!(
            decode_file_uri_windows("server/share/file%201.ab"),
            PathBuf::from(r"\\server\share\file 1.ab")
        );
    }
}
