use std::path::PathBuf;
use std::sync::Arc;

use ab_core::{OpenedBundle, encode_png, load_thumbnail_from_bytes, load_thumbnail_from_path};

fn sample_path(rel: &str) -> PathBuf {
    let root = std::env::var_os("AB_SAMPLE_DIR")
        .expect("请设置环境变量 AB_SAMPLE_DIR 指向 AssetBundleImages 目录");
    PathBuf::from(root).join(rel)
}

#[test]
#[ignore = "需要设置 AB_SAMPLE_DIR 指向 AssetBundleImages 目录"]
fn single_texture_jacket_matches_unitypy_orientation() {
    let sample = sample_path("jacket/ui_jacket_000008.ab");
    let opened = OpenedBundle::open_path(&sample).expect("打开单图 ab 失败");
    assert_eq!(opened.metadata.signature.as_deref(), Some("UnityFS"));
    assert_eq!(opened.metadata.bundle_version, Some(6));
    assert_eq!(opened.metadata.unity_version.as_deref(), Some("2018.4.7f1"));
    assert_eq!(opened.textures.len(), 1);

    let tex_desc = &opened.textures[0];
    assert_eq!(tex_desc.width, 400);
    assert_eq!(tex_desc.height, 400);
    assert!(
        tex_desc.format_name.contains("BC7"),
        "unexpected format: {}",
        tex_desc.format_name
    );

    let decoded = opened.decode_texture(0).expect("解码贴图失败");
    assert_eq!(decoded.width, 400);
    assert_eq!(decoded.height, 400);
    assert_eq!(decoded.straight_rgba.len(), 400 * 400 * 4);
    assert!(decoded.mip_chain.levels.len() >= 4);

    if let Some(ref_png) = std::env::var_os("AB_REF_JACKET_PNG") {
        let ref_img = image::open(ref_png)
            .expect("读取参考 PNG 失败")
            .to_rgba8();
        assert_eq!(ref_img.dimensions(), (400, 400));

        // 检查四个角和中心像素，确保没有垂直翻转错误或通道错位
        let sample_points = [(0, 0), (399, 0), (0, 399), (399, 399), (200, 200)];
        for (x, y) in sample_points {
            let idx = (y as usize * 400 + x as usize) * 4;
            let got = &decoded.straight_rgba[idx..idx + 4];
            let exp = ref_img.get_pixel(x, y).0;
            for c in 0..4 {
                let diff = got[c].abs_diff(exp[c]);
                assert!(
                    diff <= 4,
                    "pixel ({x},{y}) ch {c} mismatch: got={got:?}, expected={exp:?}"
                );
            }
        }
    }

    let png = encode_png(decoded.width, decoded.height, &decoded.straight_rgba)
        .expect("编码 PNG 失败");
    assert!(png.starts_with(b"\x89PNG\r\n\x1a\n"));
}

#[test]
#[ignore = "需要设置 AB_SAMPLE_DIR 指向 AssetBundleImages 目录"]
fn multi_texture_bundle_and_fast_thumbnail() {
    let sample = sample_path("navichara/prefab/ui_navichara_00.ab");
    let opened = OpenedBundle::open_path(&sample).expect("打开多图 ab 失败");
    assert_eq!(opened.textures.len(), 31);
    assert!(opened.metadata.total_objects >= 31);
    assert!(
        opened
            .metadata
            .asset_counts
            .iter()
            .any(|(name, count)| name == "Texture2D" && *count == 31)
    );

    let probe = load_thumbnail_from_path(&sample, 128).expect("提取缩略图失败");
    assert_eq!(probe.texture_count, 31);
    let thumb = probe.thumbnail.expect("应返回第一张缩略图");
    assert!(thumb.width.max(thumb.height) <= 128);
    assert!(thumb.width > 0 && thumb.height > 0);
}

#[test]
#[ignore = "需要设置 AB_SAMPLE_DIR 指向 AssetBundleImages 目录"]
fn no_texture_bundle_reports_zero_textures_and_asset_counts() {
    let sample = sample_path("map/animation/island/islandbase_sea/idle.ab");
    let bytes: Arc<[u8]> = std::fs::read(&sample).unwrap().into();
    let opened = OpenedBundle::open_bytes("idle.ab", bytes.clone()).expect("打开无图 ab 失败");
    assert!(opened.textures.is_empty());
    assert!(
        opened
            .metadata
            .asset_counts
            .iter()
            .any(|(name, count)| name == "AnimationClip" && *count >= 1)
    );
    assert!(
        opened
            .metadata
            .asset_counts
            .iter()
            .any(|(name, count)| name == "AssetBundle" && *count >= 1)
    );

    let probe = load_thumbnail_from_bytes("idle.ab", bytes, 256).expect("探测缩略图失败");
    assert_eq!(probe.texture_count, 0);
    assert!(probe.thumbnail.is_none());
}
