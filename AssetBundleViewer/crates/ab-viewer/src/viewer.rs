use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Instant;

use ab_core::DecodedTexture;
use eframe::egui::{self, Color32, ColorImage, Mesh, Pos2, Rect, TextureHandle, TextureOptions, Vec2, pos2};

static NEXT_TEXTURE_UID: AtomicU64 = AtomicU64::new(1);

/// 图像几何变换状态（旋转 + 翻转）
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct ImageTransform {
    /// 顺时针 90° 的次数（0..=3）
    pub rotation_steps: u8,
    pub flip_h: bool,
    pub flip_v: bool,
}

impl ImageTransform {
    /// 内部约定为先旋转源图 `rotation_steps` 次顺时针，再在屏幕空间应用 `flip_h`/`flip_v`。
    /// 再次 90° 旋转时需先交换翻转轴，保持与屏幕空间操作的组合语义一致。
    pub fn rotate_cw(&mut self) {
        std::mem::swap(&mut self.flip_h, &mut self.flip_v);
        self.rotation_steps = (self.rotation_steps + 1) % 4;
    }

    pub fn rotate_ccw(&mut self) {
        std::mem::swap(&mut self.flip_h, &mut self.flip_v);
        self.rotation_steps = (self.rotation_steps + 3) % 4;
    }

    pub fn toggle_flip_h(&mut self) {
        self.flip_h = !self.flip_h;
    }

    pub fn toggle_flip_v(&mut self) {
        self.flip_v = !self.flip_v;
    }

    /// 变换后的显示宽高（逻辑像素基准）
    pub fn oriented_size(self, w: u32, h: u32) -> (u32, u32) {
        if self.rotation_steps % 2 == 1 {
            (h, w)
        } else {
            (w, h)
        }
    }

    /// 计算屏幕四个角（TL, TR, BR, BL）对应的源图 UV 坐标
    pub fn corner_uvs(self) -> [Pos2; 4] {
        // 前向为 F * R^k（先旋转再在屏幕空间翻转），逆映射为 R^(-k) * F（先翻转再逆时针旋转）
        let base = [
            Vec2::new(-0.5, -0.5), // TL
            Vec2::new(0.5, -0.5),  // TR
            Vec2::new(0.5, 0.5),   // BR
            Vec2::new(-0.5, 0.5),  // BL
        ];
        base.map(|mut v| {
            if self.flip_h {
                v.x = -v.x;
            }
            if self.flip_v {
                v.y = -v.y;
            }
            // 屏幕 -> 源图：逆时针旋转 rotation_steps 次
            for _ in 0..self.rotation_steps {
                v = Vec2::new(v.y, -v.x);
            }
            pos2(v.x + 0.5, v.y + 0.5)
        })
    }

    /// 将直通 RGBA8 源图按当前变换生成新图像（供剪贴板复制 / PNG 导出使用）
    pub fn apply_to_straight_rgba(self, w: u32, h: u32, src: &[u8]) -> (u32, u32, Vec<u8>) {
        if self.rotation_steps == 0 && !self.flip_h && !self.flip_v {
            return (w, h, src.to_vec());
        }
        let (dw, dh) = self.oriented_size(w, h);
        let mut dst = vec![0u8; dw as usize * dh as usize * 4];
        for dy in 0..dh {
            for dx in 0..dw {
                let mut x = dx as i64;
                let mut y = dy as i64;
                let mut cur_w = dw as i64;
                let mut cur_h = dh as i64;

                // 与 corner_uvs 保持相同逆映射顺序：先在屏幕空间翻转，再逆旋转回源图
                if self.flip_h {
                    x = cur_w - 1 - x;
                }
                if self.flip_v {
                    y = cur_h - 1 - y;
                }
                for _ in 0..self.rotation_steps {
                    let nx = y;
                    let ny = cur_w - 1 - x;
                    x = nx;
                    y = ny;
                    std::mem::swap(&mut cur_w, &mut cur_h);
                }

                let si = (y as usize * w as usize + x as usize) * 4;
                let di = (dy as usize * dw as usize + dx as usize) * 4;
                dst[di..di + 4].copy_from_slice(&src[si..si + 4]);
            }
        }
        (dw, dh, dst)
    }
}

/// 当前主画布的图像纹理缓存（按需上传 MipChain 中的某一层）
pub struct ActiveTexture {
    uid: u64,
    pub loaded_at: Instant,
    pub is_alpha8: bool,
    pub decoded: DecodedTexture,
    mip_handles: Vec<Option<TextureHandle>>,
    nearest_handle: Option<TextureHandle>,
}

impl ActiveTexture {
    pub fn new(decoded: DecodedTexture, is_alpha8: bool) -> Self {
        let len = decoded.mip_chain.levels.len();
        Self {
            uid: NEXT_TEXTURE_UID.fetch_add(1, Ordering::Relaxed),
            loaded_at: Instant::now(),
            is_alpha8,
            decoded,
            mip_handles: vec![None; len],
            nearest_handle: None,
        }
    }

    /// 获取适合当前显示尺寸与缩放比例的 GPU 纹理（缩小时选 mip 抗锯齿，大倍放大切换 Nearest）
    pub fn texture_for_display(
        &mut self,
        ctx: &egui::Context,
        display_phys_w: f32,
        display_phys_h: f32,
        zoom: f32,
    ) -> &TextureHandle {
        if zoom >= 4.0 {
            if self.nearest_handle.is_none() {
                let lvl = &self.decoded.mip_chain.levels[0];
                let img = ColorImage::from_rgba_premultiplied(
                    [lvl.width as usize, lvl.height as usize],
                    &lvl.premul_rgba,
                );
                self.nearest_handle = Some(ctx.load_texture(
                    format!("ab-main-{}-nearest", self.uid),
                    img,
                    TextureOptions::NEAREST,
                ));
            }
            return self.nearest_handle.as_ref().unwrap();
        }

        let level = self
            .decoded
            .mip_chain
            .select_level(display_phys_w, display_phys_h);
        if self.mip_handles[level].is_none() {
            let lvl = &self.decoded.mip_chain.levels[level];
            let img = ColorImage::from_rgba_premultiplied(
                [lvl.width as usize, lvl.height as usize],
                &lvl.premul_rgba,
            );
            self.mip_handles[level] = Some(ctx.load_texture(
                format!("ab-main-{}-mip-{level}", self.uid),
                img,
                TextureOptions::LINEAR,
            ));
        }
        self.mip_handles[level].as_ref().unwrap()
    }
}

/// 在指定矩形内绘制适应亮暗主题的透明棋盘格（支持整体 alpha 淡入淡出）
pub fn paint_checkerboard_alpha(
    painter: &egui::Painter,
    rect: Rect,
    dark_mode: bool,
    tile: f32,
    alpha: f32,
) {
    let a = (alpha.clamp(0.0, 1.0) * 255.0).round() as u8;
    if a == 0 {
        return;
    }
    let (c1, c2) = if dark_mode {
        (
            Color32::from_rgba_unmultiplied(44, 44, 44, a),
            Color32::from_rgba_unmultiplied(58, 58, 58, a),
        )
    } else {
        (
            Color32::from_rgba_unmultiplied(236, 236, 236, a),
            Color32::from_rgba_unmultiplied(214, 214, 214, a),
        )
    };

    painter.rect_filled(rect, 0.0, c1);
    let clipped = painter.with_clip_rect(rect);
    let cols = (rect.width() / tile).ceil() as i32;
    let rows = (rect.height() / tile).ceil() as i32;
    for r in 0..rows {
        for c in 0..cols {
            if (r + c) % 2 == 1 {
                let min = pos2(rect.left() + c as f32 * tile, rect.top() + r as f32 * tile);
                let cell = Rect::from_min_size(min, Vec2::splat(tile));
                clipped.rect_filled(cell, 0.0, c2);
            }
        }
    }
}

/// 在指定矩形内绘制适应亮暗主题的透明棋盘格
pub fn paint_checkerboard(painter: &egui::Painter, rect: Rect, dark_mode: bool, tile: f32) {
    paint_checkerboard_alpha(painter, rect, dark_mode, tile, 1.0);
}

/// 绘制支持任意 90° 旋转与翻转的纹理四边形
pub fn paint_transformed_texture(
    painter: &egui::Painter,
    rect: Rect,
    texture: &TextureHandle,
    transform: ImageTransform,
    tint: Color32,
) {
    let uvs = transform.corner_uvs();
    let mut mesh = Mesh::with_texture(texture.id());
    mesh.vertices.push(egui::epaint::Vertex {
        pos: rect.left_top(),
        uv: uvs[0],
        color: tint,
    });
    mesh.vertices.push(egui::epaint::Vertex {
        pos: rect.right_top(),
        uv: uvs[1],
        color: tint,
    });
    mesh.vertices.push(egui::epaint::Vertex {
        pos: rect.right_bottom(),
        uv: uvs[2],
        color: tint,
    });
    mesh.vertices.push(egui::epaint::Vertex {
        pos: rect.left_bottom(),
        uv: uvs[3],
        color: tint,
    });
    mesh.add_triangle(0, 1, 2);
    mesh.add_triangle(0, 2, 3);
    painter.add(egui::Shape::mesh(mesh));
}

/// 计算适应视图矩形的默认缩放比例（小于等于视图时返回 1.0，不主动放大）
pub fn compute_fit_zoom(viewport: Vec2, oriented_w: u32, oriented_h: u32) -> f32 {
    if oriented_w == 0 || oriented_h == 0 || viewport.x <= 8.0 || viewport.y <= 8.0 {
        return 1.0;
    }
    let pad = 24.0;
    let avail_w = (viewport.x - pad).max(16.0);
    let avail_h = (viewport.y - pad).max(16.0);
    let zx = avail_w / oriented_w as f32;
    let zy = avail_h / oriented_h as f32;
    zx.min(zy).min(1.0).max(0.05)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn sample_2x2() -> Vec<u8> {
        // TL=1, TR=2, BL=3, BR=4
        vec![
            1, 0, 0, 255, 2, 0, 0, 255, // row 0
            3, 0, 0, 255, 4, 0, 0, 255, // row 1
        ]
    }

    fn px_r(img: &[u8], x: usize, y: usize) -> u8 {
        img[(y * 2 + x) * 4]
    }

    #[test]
    fn screen_space_rotate_and_flip_consistency() {
        let src = sample_2x2();

        // 顺时针旋转 90°: [[3,1],[4,2]]
        let mut t = ImageTransform::default();
        t.rotate_cw();
        let (_, _, out) = t.apply_to_straight_rgba(2, 2, &src);
        assert_eq!([px_r(&out, 0, 0), px_r(&out, 1, 0), px_r(&out, 1, 1), px_r(&out, 0, 1)], [3, 1, 2, 4]);

        // 再在屏幕空间水平翻转: [[1,3],[2,4]]
        t.toggle_flip_h();
        let (_, _, out) = t.apply_to_straight_rgba(2, 2, &src);
        assert_eq!([px_r(&out, 0, 0), px_r(&out, 1, 0), px_r(&out, 1, 1), px_r(&out, 0, 1)], [1, 3, 4, 2]);

        // 再顺时针旋转 90°: [[2,1],[4,3]]
        t.rotate_cw();
        let (_, _, out) = t.apply_to_straight_rgba(2, 2, &src);
        assert_eq!([px_r(&out, 0, 0), px_r(&out, 1, 0), px_r(&out, 1, 1), px_r(&out, 0, 1)], [2, 1, 3, 4]);

        // corner_uvs 四个角采样结果必须与 apply_to_straight_rgba 四角完全一致
        let expected_corners = [px_r(&out, 0, 0), px_r(&out, 1, 0), px_r(&out, 1, 1), px_r(&out, 0, 1)];
        let uvs = t.corner_uvs();
        let sampled_corners = uvs.map(|uv| {
            let sx = if uv.x < 0.5 { 0 } else { 1 };
            let sy = if uv.y < 0.5 { 0 } else { 1 };
            px_r(&src, sx, sy)
        });
        assert_eq!(sampled_corners, expected_corners);
    }

    #[test]
    fn all_d4_states_uv_matches_pixel_transform() {
        let src = sample_2x2();
        for rot in 0..4u8 {
            for flip_h in [false, true] {
                for flip_v in [false, true] {
                    let t = ImageTransform {
                        rotation_steps: rot,
                        flip_h,
                        flip_v,
                    };
                    let (_, _, out) = t.apply_to_straight_rgba(2, 2, &src);
                    let expected = [px_r(&out, 0, 0), px_r(&out, 1, 0), px_r(&out, 1, 1), px_r(&out, 0, 1)];
                    let sampled = t.corner_uvs().map(|uv| {
                        let sx = if uv.x < 0.5 { 0 } else { 1 };
                        let sy = if uv.y < 0.5 { 0 } else { 1 };
                        px_r(&src, sx, sy)
                    });
                    assert_eq!(sampled, expected, "mismatch for {t:?}");
                }
            }
        }
    }
}
