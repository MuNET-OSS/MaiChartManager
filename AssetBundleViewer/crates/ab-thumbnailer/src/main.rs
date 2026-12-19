use std::path::PathBuf;
use std::process::ExitCode;

use ab_core::{encode_png, load_thumbnail_from_path};

fn parse_input_arg(arg: &str) -> PathBuf {
    if let Some(rest) = arg.strip_prefix("file://") {
        let path_part = rest.strip_prefix("localhost").unwrap_or(rest);
        PathBuf::from(percent_decode(path_part))
    } else {
        PathBuf::from(arg)
    }
}

fn percent_decode(input: &str) -> String {
    let bytes = input.as_bytes();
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
    String::from_utf8_lossy(&out).into_owned()
}

fn hex_val(b: u8) -> Option<u8> {
    match b {
        b'0'..=b'9' => Some(b - b'0'),
        b'a'..=b'f' => Some(b - b'a' + 10),
        b'A'..=b'F' => Some(b - b'A' + 10),
        _ => None,
    }
}

fn main() -> ExitCode {
    let mut args = std::env::args();
    let prog = args.next().unwrap_or_else(|| "unity-thumbnailer".to_owned());
    let (Some(input_arg), Some(output_arg), Some(size_arg), None) =
        (args.next(), args.next(), args.next(), args.next())
    else {
        eprintln!("Usage: {prog} <input> <output> <size>");
        return ExitCode::FAILURE;
    };

    let Ok(size) = size_arg.parse::<u32>() else {
        eprintln!("invalid size: {size_arg}");
        return ExitCode::FAILURE;
    };
    if size == 0 {
        eprintln!("size must be greater than 0");
        return ExitCode::FAILURE;
    }

    let input_path = parse_input_arg(&input_arg);
    let probe = match load_thumbnail_from_path(&input_path, size) {
        Ok(p) => p,
        Err(err) => {
            eprintln!("load failed: {err}");
            return ExitCode::FAILURE;
        }
    };

    let Some(thumb) = probe.thumbnail else {
        eprintln!("no Texture2D found");
        return ExitCode::FAILURE;
    };

    let png = match encode_png(thumb.width, thumb.height, &thumb.rgba) {
        Ok(bytes) => bytes,
        Err(err) => {
            eprintln!("encode failed: {err}");
            return ExitCode::FAILURE;
        }
    };

    if let Err(err) = std::fs::write(&output_arg, png) {
        eprintln!("write failed: {err}");
        return ExitCode::FAILURE;
    }

    ExitCode::SUCCESS
}
