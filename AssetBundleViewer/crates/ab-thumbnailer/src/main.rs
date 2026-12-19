use std::process::ExitCode;

use ab_core::{encode_png, load_thumbnail_from_path, parse_input_path};

fn main() -> ExitCode {
    let mut args = std::env::args_os();
    let prog = args
        .next()
        .map(|s| s.to_string_lossy().into_owned())
        .unwrap_or_else(|| "unity-thumbnailer".to_owned());
    let (Some(input_arg), Some(output_arg), Some(size_arg), None) =
        (args.next(), args.next(), args.next(), args.next())
    else {
        eprintln!("Usage: {prog} <input> <output> <size>");
        return ExitCode::FAILURE;
    };

    let Ok(size_str) = size_arg.into_string() else {
        eprintln!("invalid size: non-UTF-8 argument");
        return ExitCode::FAILURE;
    };
    let Ok(size) = size_str.parse::<u32>() else {
        eprintln!("invalid size: {size_str}");
        return ExitCode::FAILURE;
    };
    if size == 0 {
        eprintln!("size must be greater than 0");
        return ExitCode::FAILURE;
    }

    let input_path = parse_input_path(&input_arg);
    let probe = match load_thumbnail_from_path(&input_path, size) {
        Ok(p) => p,
        Err(err) => {
            eprintln!("load failed: {err}");
            return ExitCode::FAILURE;
        }
    };

    let Some(thumb) = probe.thumbnail else {
        if probe.texture_count == 0 {
            eprintln!("no Texture2D found");
        } else {
            eprintln!("failed to decode any Texture2D");
        }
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
