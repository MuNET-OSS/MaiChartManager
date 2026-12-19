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

/// 在预乘 Alpha 空间执行高质量缩放：先做 2x 级联 box 降采样消除锯齿，再用双线性采样到精确尺寸
pub fn downsample_premultiplied_rgba(
    straight_src: &[u8],
    src_w: u32,
    src_h: u32,
    dst_w: u32,
    dst_h: u32,
) -> Vec<u8> {
    if src_w == 0 || src_h == 0 || dst_w == 0 || dst_h == 0 {
        return Vec::new();
    }
    let mut cur = straight_to_premul(straight_src);
    let mut cw = src_w;
    let mut ch = src_h;

    // 级联 2x box 过滤保证缩小倍数 >2 时每个源像素都参与平均，避免混叠摩尔纹
    while cw / 2 >= dst_w && ch / 2 >= dst_h && (cw > 1 || ch > 1) {
        let nw = (cw / 2).max(1);
        let nh = (ch / 2).max(1);
        cur = box_downsample_2x(&cur, cw, ch, nw, nh);
        cw = nw;
        ch = nh;
    }

    if cw == dst_w && ch == dst_h {
        return cur;
    }
    bilinear_resample_rgba(&cur, cw, ch, dst_w, dst_h)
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

/// 2x 覆盖面积平均降采样（处理奇数边长）
fn box_downsample_2x(src: &[u8], src_w: u32, src_h: u32, dst_w: u32, dst_h: u32) -> Vec<u8> {
    let mut out = vec![0u8; dst_w as usize * dst_h as usize * 4];
    let sw = src_w as usize;
    let sh = src_h as usize;

    for dy in 0..dst_h as usize {
        let y0 = (dy * sh) / dst_h as usize;
        let y1 = (((dy + 1) * sh) + dst_h as usize - 1) / dst_h as usize;
        let y1 = y1.min(sh).max(y0 + 1);

        for dx in 0..dst_w as usize {
            let x0 = (dx * sw) / dst_w as usize;
            let x1 = (((dx + 1) * sw) + dst_w as usize - 1) / dst_w as usize;
            let x1 = x1.min(sw).max(x0 + 1);

            let mut acc = [0u32; 4];
            let mut count = 0u32;
            for sy in y0..y1 {
                let row = sy * sw * 4;
                for sx in x0..x1 {
                    let i = row + sx * 4;
                    acc[0] += src[i] as u32;
                    acc[1] += src[i + 1] as u32;
                    acc[2] += src[i + 2] as u32;
                    acc[3] += src[i + 3] as u32;
                    count += 1;
                }
            }
            let half = count / 2;
            let oi = (dy * dst_w as usize + dx) * 4;
            out[oi] = ((acc[0] + half) / count) as u8;
            out[oi + 1] = ((acc[1] + half) / count) as u8;
            out[oi + 2] = ((acc[2] + half) / count) as u8;
            out[oi + 3] = ((acc[3] + half) / count) as u8;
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
