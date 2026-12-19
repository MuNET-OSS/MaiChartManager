/// 直通 Alpha 的 RGBA8 图像（自顶向下行序）
#[derive(Debug, Clone)]
pub struct StraightRgbaImage {
    pub width: u32,
    pub height: u32,
    pub rgba: Vec<u8>,
}

/// 预乘 Alpha 的 RGBA8 图像（自顶向下行序，可直接交给 egui ColorImage）
#[derive(Debug, Clone)]
pub struct PremulRgbaImage {
    pub width: u32,
    pub height: u32,
    pub rgba: Vec<u8>,
}

/// 单层 mip 图像（预乘 Alpha）
#[derive(Debug, Clone)]
pub struct MipLevel {
    pub width: u32,
    pub height: u32,
    pub premul_rgba: Vec<u8>,
}

/// 预乘 Alpha 的 mipmap 金字塔，供查看器缩小时按物理像素尺寸选层实现抗锯齿
#[derive(Debug, Clone)]
pub struct MipChain {
    pub levels: Vec<MipLevel>,
}

impl MipChain {
    /// 从自顶向下的直通 RGBA8 原图构建从 level 0 到 <= 32px 的预乘 mipmap 链
    pub fn from_straight_rgba(width: u32, height: u32, straight_rgba: &[u8]) -> Self {
        let expected_len = width as usize * height as usize * 4;
        assert_eq!(
            straight_rgba.len(),
            expected_len,
            "straight_rgba length {} does not match {}x{}x4 ({})",
            straight_rgba.len(),
            width,
            height,
            expected_len
        );
        if width == 0 || height == 0 {
            return Self { levels: Vec::new() };
        }
        let mut levels = Vec::new();
        let level0 = straight_to_premul(straight_rgba);
        levels.push(MipLevel {
            width,
            height,
            premul_rgba: level0,
        });

        while let Some(prev) = levels.last() {
            if prev.width.max(prev.height) <= 32 {
                break;
            }
            let nw = (prev.width / 2).max(1);
            let nh = (prev.height / 2).max(1);
            if nw == prev.width && nh == prev.height {
                break;
            }
            let down = box_downsample_2x(&prev.premul_rgba, prev.width, prev.height, nw, nh);
            levels.push(MipLevel {
                width: nw,
                height: nh,
                premul_rgba: down,
            });
        }

        Self { levels }
    }

    pub fn original_size(&self) -> (u32, u32) {
        self.levels
            .first()
            .map_or((0, 0), |l| (l.width, l.height))
    }

    /// 根据显示区域的物理像素尺寸挑选合适的 mip 层（偏大一层配合 GPU 线性过滤更锐利且无闪烁）
    pub fn select_level(&self, display_phys_w: f32, display_phys_h: f32) -> usize {
        if self.levels.len() <= 1 || display_phys_w <= 0.0 || display_phys_h <= 0.0 {
            return 0;
        }
        let (ow, oh) = self.original_size();
        let ratio = (ow as f32 / display_phys_w).max(oh as f32 / display_phys_h);
        if ratio <= 1.0 {
            return 0;
        }
        let level = ratio.log2().floor() as usize;
        level.min(self.levels.len() - 1)
    }
}

/// 垂直翻转 RGBA8 像素行（Unity 自底向上 -> 标准自顶向下）
pub fn flip_vertical_rgba(width: u32, height: u32, rgba: &mut [u8]) {
    let row_bytes = width as usize * 4;
    let h = height as usize;
    if row_bytes == 0 || h <= 1 || rgba.len() != row_bytes * h {
        return;
    }
    for y in 0..(h / 2) {
        let top = y * row_bytes;
        let bottom = (h - 1 - y) * row_bytes;
        let (head, tail) = rgba.split_at_mut(bottom);
        head[top..top + row_bytes].swap_with_slice(&mut tail[..row_bytes]);
    }
}

/// 直通 RGBA8 转为预乘 Alpha RGBA8
pub fn straight_to_premul(src: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(src.len());
    for px in src.chunks_exact(4) {
        let a = px[3] as u32;
        out.push(((px[0] as u32 * a + 127) / 255) as u8);
        out.push(((px[1] as u32 * a + 127) / 255) as u8);
        out.push(((px[2] as u32 * a + 127) / 255) as u8);
        out.push(px[3]);
    }
    out
}

/// 预乘 Alpha RGBA8 还原为直通 RGBA8
pub fn premul_to_straight(src: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(src.len());
    for px in src.chunks_exact(4) {
        let a = px[3];
        if a == 0 {
            out.extend_from_slice(&[0, 0, 0, 0]);
        } else if a == 255 {
            out.extend_from_slice(px);
        } else {
            let a_u = a as u32;
            out.push(((px[0] as u32 * 255 + a_u / 2) / a_u).min(255) as u8);
            out.push(((px[1] as u32 * 255 + a_u / 2) / a_u).min(255) as u8);
            out.push(((px[2] as u32 * 255 + a_u / 2) / a_u).min(255) as u8);
            out.push(a);
        }
    }
    out
}

/// 计算等比适应 `max_size` 的目标尺寸（不放大原图）
pub fn fit_within(width: u32, height: u32, max_size: u32) -> (u32, u32) {
    if width == 0 || height == 0 || max_size == 0 {
        return (width, height);
    }
    let long = width.max(height);
    if long <= max_size {
        return (width, height);
    }
    let scale = max_size as f64 / long as f64;
    let dst_w = ((width as f64 * scale).round() as u32).max(1);
    let dst_h = ((height as f64 * scale).round() as u32).max(1);
    (dst_w, dst_h)
}

/// 在预乘 Alpha 空间执行高质量缩放：先按宽高独立做 2x 级联 box 降采样消除锯齿，再用双线性采样到精确尺寸
pub fn downsample_premultiplied_rgba(
    straight_src: &[u8],
    src_w: u32,
    src_h: u32,
    dst_w: u32,
    dst_h: u32,
) -> Vec<u8> {
    let expected_len = src_w as usize * src_h as usize * 4;
    assert_eq!(
        straight_src.len(),
        expected_len,
        "straight_src length {} does not match {}x{}x4 ({})",
        straight_src.len(),
        src_w,
        src_h,
        expected_len
    );
    if src_w == 0 || src_h == 0 || dst_w == 0 || dst_h == 0 {
        return Vec::new();
    }
    let cur = straight_to_premul(straight_src);
    downsample_premul_in_place(cur, src_w, src_h, dst_w, dst_h)
}

fn downsample_premul_in_place(
    mut cur: Vec<u8>,
    src_w: u32,
    src_h: u32,
    dst_w: u32,
    dst_h: u32,
) -> Vec<u8> {
    let mut cw = src_w;
    let mut ch = src_h;

    // 宽高独立判断是否需要 2x 降采样，避免极窄宽图过早退回双线性采样产生混叠
    while cw / 2 >= dst_w || ch / 2 >= dst_h {
        let nw = if cw / 2 >= dst_w { (cw / 2).max(1) } else { cw };
        let nh = if ch / 2 >= dst_h { (ch / 2).max(1) } else { ch };
        if nw == cw && nh == ch {
            break;
        }
        cur = box_downsample_2x(&cur, cw, ch, nw, nh);
        cw = nw;
        ch = nh;
    }

    if cw == dst_w && ch == dst_h {
        return cur;
    }
    bilinear_resample_rgba(&cur, cw, ch, dst_w, dst_h)
}

/// 从已有的预乘 Alpha RGBA 图像等比缩放到 `max_size` 以内（复用 MipChain 层避免重复转换与大图扫描）
pub fn resize_fit_premul_from_premul(
    premul_src: &[u8],
    src_w: u32,
    src_h: u32,
    max_size: u32,
) -> PremulRgbaImage {
    let expected_len = src_w as usize * src_h as usize * 4;
    assert_eq!(
        premul_src.len(),
        expected_len,
        "premul_src length {} does not match {}x{}x4 ({})",
        premul_src.len(),
        src_w,
        src_h,
        expected_len
    );
    let (dst_w, dst_h) = fit_within(src_w, src_h, max_size);
    if src_w == 0 || src_h == 0 || dst_w == 0 || dst_h == 0 {
        return PremulRgbaImage {
            width: dst_w,
            height: dst_h,
            rgba: Vec::new(),
        };
    }
    let rgba = if dst_w == src_w && dst_h == src_h {
        premul_src.to_vec()
    } else {
        downsample_premul_in_place(premul_src.to_vec(), src_w, src_h, dst_w, dst_h)
    };
    PremulRgbaImage {
        width: dst_w,
        height: dst_h,
        rgba,
    }
}

/// 在预乘 Alpha 空间等比缩放到 `max_size` 以内，返回预乘 RGBA（供 egui 显示）
pub fn resize_fit_premul(
    straight_src: &[u8],
    src_w: u32,
    src_h: u32,
    max_size: u32,
) -> PremulRgbaImage {
    let (dst_w, dst_h) = fit_within(src_w, src_h, max_size);
    let rgba = downsample_premultiplied_rgba(straight_src, src_w, src_h, dst_w, dst_h);
    PremulRgbaImage {
        width: dst_w,
        height: dst_h,
        rgba,
    }
}

/// 在预乘 Alpha 空间等比缩放到 `max_size` 以内，还原为直通 RGBA（供 PNG/缩略图输出）
pub fn resize_fit_straight(
    straight_src: &[u8],
    src_w: u32,
    src_h: u32,
    max_size: u32,
) -> StraightRgbaImage {
    let (dst_w, dst_h) = fit_within(src_w, src_h, max_size);
    if dst_w == src_w && dst_h == src_h {
        return StraightRgbaImage {
            width: src_w,
            height: src_h,
            rgba: straight_src.to_vec(),
        };
    }
    let premul = downsample_premultiplied_rgba(straight_src, src_w, src_h, dst_w, dst_h);
    StraightRgbaImage {
        width: dst_w,
        height: dst_h,
        rgba: premul_to_straight(&premul),
    }
}

/// 精确整数面积加权降采样（奇数尺寸不重复计入边界像素，保证能量守恒）
fn box_downsample_2x(src: &[u8], src_w: u32, src_h: u32, dst_w: u32, dst_h: u32) -> Vec<u8> {
    let mut out = vec![0u8; dst_w as usize * dst_h as usize * 4];
    let sw = src_w as u64;
    let sh = src_h as u64;
    let dw = dst_w as u64;
    let dh = dst_h as u64;
    let total_weight = sw * sh;
    let half_weight = total_weight / 2;

    for dy in 0..dh {
        let dy0 = dy * sh;
        let dy1 = (dy + 1) * sh;
        let sy_start = dy0 / dh;
        let sy_end = dy1.div_ceil(dh).min(sh);

        for dx in 0..dw {
            let dx0 = dx * sw;
            let dx1 = (dx + 1) * sw;
            let sx_start = dx0 / dw;
            let sx_end = dx1.div_ceil(dw).min(sw);

            let mut acc = [0u64; 4];
            for sy in sy_start..sy_end {
                let sy0 = sy * dh;
                let sy1 = (sy + 1) * dh;
                let wy = sy1.min(dy1) - sy0.max(dy0);
                let row = sy as usize * src_w as usize * 4;
                for sx in sx_start..sx_end {
                    let sx0 = sx * dw;
                    let sx1 = (sx + 1) * dw;
                    let wx = sx1.min(dx1) - sx0.max(dx0);
                    let w = wx * wy;
                    let i = row + sx as usize * 4;
                    acc[0] += src[i] as u64 * w;
                    acc[1] += src[i + 1] as u64 * w;
                    acc[2] += src[i + 2] as u64 * w;
                    acc[3] += src[i + 3] as u64 * w;
                }
            }
            let oi = (dy as usize * dst_w as usize + dx as usize) * 4;
            out[oi] = ((acc[0] + half_weight) / total_weight) as u8;
            out[oi + 1] = ((acc[1] + half_weight) / total_weight) as u8;
            out[oi + 2] = ((acc[2] + half_weight) / total_weight) as u8;
            out[oi + 3] = ((acc[3] + half_weight) / total_weight) as u8;
        }
    }

    out
}

/// 区域感知的双线性重采样（已在预乘 Alpha 空间）
fn bilinear_resample_rgba(src: &[u8], src_w: u32, src_h: u32, dst_w: u32, dst_h: u32) -> Vec<u8> {
    let mut out = vec![0u8; dst_w as usize * dst_h as usize * 4];
    let sw = src_w as f32;
    let sh = src_h as f32;
    let dw = dst_w as f32;
    let dh = dst_h as f32;
    let max_x = (src_w - 1) as i32;
    let max_y = (src_h - 1) as i32;

    for dy in 0..dst_h {
        let sy = ((dy as f32 + 0.5) * sh / dh - 0.5).clamp(0.0, max_y as f32);
        let y0 = sy.floor() as i32;
        let y1 = (y0 + 1).min(max_y);
        let wy = sy - y0 as f32;
        let wy0 = 1.0 - wy;

        for dx in 0..dst_w {
            let sx = ((dx as f32 + 0.5) * sw / dw - 0.5).clamp(0.0, max_x as f32);
            let x0 = sx.floor() as i32;
            let x1 = (x0 + 1).min(max_x);
            let wx = sx - x0 as f32;
            let wx0 = 1.0 - wx;

            let i00 = (y0 as usize * src_w as usize + x0 as usize) * 4;
            let i10 = (y0 as usize * src_w as usize + x1 as usize) * 4;
            let i01 = (y1 as usize * src_w as usize + x0 as usize) * 4;
            let i11 = (y1 as usize * src_w as usize + x1 as usize) * 4;

            let w00 = wx0 * wy0;
            let w10 = wx * wy0;
            let w01 = wx0 * wy;
            let w11 = wx * wy;

            let oi = (dy as usize * dst_w as usize + dx as usize) * 4;
            for c in 0..4 {
                let v = src[i00 + c] as f32 * w00
                    + src[i10 + c] as f32 * w10
                    + src[i01 + c] as f32 * w01
                    + src[i11 + c] as f32 * w11;
                out[oi + c] = v.round().clamp(0.0, 255.0) as u8;
            }
        }
    }

    out
}

/// 将直通 RGBA8 图像编码为 PNG 字节
pub fn encode_png(width: u32, height: u32, straight_rgba: &[u8]) -> Result<Vec<u8>, image::ImageError> {
    let mut buf = Vec::new();
    let encoder = image::codecs::png::PngEncoder::new(&mut buf);
    use image::ImageEncoder;
    encoder.write_image(
        straight_rgba,
        width,
        height,
        image::ExtendedColorType::Rgba8,
    )?;
    Ok(buf)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn odd_size_box_downsample_preserves_solid_and_energy() {
        // 5x5 均匀纯色降采样到 2x2 应保持完全一致
        let solid = [120u8, 60, 200, 255].repeat(25);
        let out = box_downsample_2x(&solid, 5, 5, 2, 2);
        assert_eq!(out, [120u8, 60, 200, 255].repeat(4));

        // 5x1 中只有中心像素为 255，降采样到 2x1 时中心权重应各占 0.5/2.5 = 20%
        let mut stripe = vec![0u8; 5 * 4];
        stripe[2 * 4] = 255;
        stripe[2 * 4 + 3] = 255;
        let out_stripe = box_downsample_2x(&stripe, 5, 1, 2, 1);
        assert_eq!(out_stripe[0], 51);
        assert_eq!(out_stripe[4], 51);
        assert_eq!(out_stripe[3], 51);
        assert_eq!(out_stripe[7], 51);
    }

    #[test]
    fn ultra_wide_downsample_cascades_width_independently() {
        // 2048x2 黑白竖条纹降采样到 128x1，每个像素平均后应接近 128 灰度
        let mut img = vec![0u8; 2048 * 2 * 4];
        for y in 0..2 {
            for x in 0..2048 {
                let v = if x % 2 == 0 { 255 } else { 0 };
                let i = (y * 2048 + x) * 4;
                img[i] = v;
                img[i + 1] = v;
                img[i + 2] = v;
                img[i + 3] = 255;
            }
        }
        let out = downsample_premultiplied_rgba(&img, 2048, 2, 128, 1);
        assert_eq!(out.len(), 128 * 4);
        for px in out.chunks_exact(4) {
            assert!(px[0].abs_diff(128) <= 2, "unexpected value: {}", px[0]);
            assert_eq!(px[3], 255);
        }
    }
}
