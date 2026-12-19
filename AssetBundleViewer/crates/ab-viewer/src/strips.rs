use std::collections::HashMap;
use std::path::PathBuf;
use std::time::Instant;

use ab_core::TextureDescriptor;
use eframe::egui::{self, Color32, CornerRadius, Rect, Sense, Stroke, StrokeKind, TextureHandle, Vec2, pos2};

use crate::i18n::Lang;
use crate::properties::fade_alpha;
use crate::style_context_menu;
use crate::viewer::paint_checkerboard;

pub const BOTTOM_ITEM_W: f32 = 82.0;
pub const BOTTOM_ITEM_H: f32 = 80.0;
pub const BOTTOM_ITEM_GAP: f32 = 6.0;
pub const BOTTOM_STEP: f32 = BOTTOM_ITEM_W + BOTTOM_ITEM_GAP;
pub const BOTTOM_LRU_CAP: usize = 160;
const BOTTOM_PREFETCH_MARGIN: usize = 12;

const SIDEBAR_ITEM_GAP: f32 = 4.0;
pub const SIDEBAR_LRU_CAP: usize = 128;
const SIDEBAR_PREFETCH_MARGIN: usize = 12;

/// 左侧栏单张贴图的缩略图状态
pub enum SidebarThumbState {
    Loaded {
        texture: TextureHandle,
        loaded_at: Instant,
        last_used: u64,
    },
    Failed {
        last_used: u64,
    },
}

impl SidebarThumbState {
    pub fn touch(&mut self, tick: u64) {
        match self {
            Self::Loaded { last_used, .. } | Self::Failed { last_used } => *last_used = tick,
        }
    }

    pub fn last_used(&self) -> u64 {
        match self {
            Self::Loaded { last_used, .. } | Self::Failed { last_used } => *last_used,
        }
    }
}

/// 淘汰超出 LRU 上限的左侧 GPU 缩略图纹理（优先保留当前选中项与可见项），返回被淘汰的索引
pub fn evict_sidebar_lru(
    cache: &mut HashMap<usize, SidebarThumbState>,
    keep_start: usize,
    keep_end: usize,
    selected_idx: usize,
) -> Vec<usize> {
    if cache.len() <= SIDEBAR_LRU_CAP {
        return Vec::new();
    }
    let mut candidates: Vec<(usize, u64)> = cache
        .iter()
        .filter(|&(idx, _)| *idx != selected_idx && (*idx < keep_start || *idx >= keep_end))
        .map(|(&idx, st)| (idx, st.last_used()))
        .collect();
    candidates.sort_by_key(|&(_, ts)| ts);
    let to_remove = cache.len().saturating_sub(SIDEBAR_LRU_CAP);
    let mut evicted = Vec::with_capacity(to_remove.min(candidates.len()));
    for (idx, _) in candidates.into_iter().take(to_remove) {
        if cache.remove(&idx).is_some() {
            evicted.push(idx);
        }
    }
    evicted
}

/// 底部栏单个 AB 文件的缓存状态
pub enum BottomThumbState {
    Loaded {
        texture_count: usize,
        is_alpha8: bool,
        texture: Option<TextureHandle>,
        loaded_at: Instant,
        last_used: u64,
    },
    Failed {
        last_used: u64,
    },
}

impl BottomThumbState {
    pub fn touch(&mut self, tick: u64) {
        match self {
            Self::Loaded { last_used, .. } | Self::Failed { last_used } => *last_used = tick,
        }
    }

    pub fn last_used(&self) -> u64 {
        match self {
            Self::Loaded { last_used, .. } | Self::Failed { last_used } => *last_used,
        }
    }
}

/// 淘汰超出 LRU 上限的底部 GPU 缩略图纹理（优先保留当前选中项与可见项），返回被淘汰的索引
pub fn evict_bottom_lru(
    cache: &mut HashMap<usize, BottomThumbState>,
    keep_start: usize,
    keep_end: usize,
    current_idx: usize,
) -> Vec<usize> {
    if cache.len() <= BOTTOM_LRU_CAP {
        return Vec::new();
    }
    let mut candidates: Vec<(usize, u64)> = cache
        .iter()
        .filter(|&(idx, _)| *idx != current_idx && (*idx < keep_start || *idx >= keep_end))
        .map(|(&idx, st)| (idx, st.last_used()))
        .collect();
    candidates.sort_by_key(|&(_, ts)| ts);
    let to_remove = cache.len().saturating_sub(BOTTOM_LRU_CAP);
    let mut evicted = Vec::with_capacity(to_remove.min(candidates.len()));
    for (idx, _) in candidates.into_iter().take(to_remove) {
        if cache.remove(&idx).is_some() {
            evicted.push(idx);
        }
    }
    evicted
}

pub enum SidebarAction {
    Select(usize),
    CopyTexture(usize),
    ExportTexture(usize),
    ExportAllTextures,
}

pub enum BottomAction {
    Select(usize),
    CopyFirstTexture(usize),
    ExportFirstTexture(usize),
    ExportAllTextures(usize),
}

pub struct SidebarStripOutput {
    pub action: Option<SidebarAction>,
    pub visible_start: usize,
    pub visible_end: usize,
    pub load_candidates: Vec<usize>,
}

/// 绘制左侧同文件多图虚拟化缩略图栏（仅在 textures.len() > 1 时调用，类似 macOS 预览.app）
pub fn show_sidebar_strip(
    root_ui: &mut egui::Ui,
    textures: &[TextureDescriptor],
    selected_idx: usize,
    cache: &mut HashMap<usize, SidebarThumbState>,
    tick: &mut u64,
    scroll_to_current: &mut bool,
    lang: Lang,
    dark_mode: bool,
    show_checkerboard: bool,
) -> SidebarStripOutput {
    let ctx = root_ui.ctx().clone();
    let mut action = None;
    let mut visible_start = 0usize;
    let mut visible_end = 0usize;
    let mut load_candidates = Vec::new();
    let accent = ctx.global_style().visuals.selection.bg_fill;
    let subtle = ctx.global_style().visuals.weak_text_color();

    egui::Panel::left("ab_inner_textures_panel")
        .resizable(true)
        .default_size(126.0)
        .size_range(96.0..=220.0)
        .show(root_ui, |ui| {
            ui.add_space(4.0);
            // 统一在 ScrollArea 外计算卡片尺寸与总高度，避免横向溢出并确保滚动偏移精确
            let item_w = (ui.available_width() - 14.0).clamp(64.0, 196.0);
            let thumb_h = (item_w * 0.72).clamp(48.0, 128.0);
            let card_h = thumb_h + 22.0;
            let step_y = card_h + SIDEBAR_ITEM_GAP;
            let total_h = (textures.len() as f32 * step_y - SIDEBAR_ITEM_GAP).max(0.0);

            let mut scroll = egui::ScrollArea::vertical()
                .id_salt("ab_sidebar_scroll")
                .auto_shrink([false, false]);

            if *scroll_to_current {
                let view_h = ui.available_height();
                let target_y = selected_idx as f32 * step_y;
                // 钳制到合法滚动范围，防止接近顶部/底部时触发回弹抽动
                let max_offset = (total_h - view_h).max(0.0);
                let desired = (target_y - (view_h - card_h) * 0.5).clamp(0.0, max_offset);
                scroll = scroll.vertical_scroll_offset(desired);
                *scroll_to_current = false;
            }

            let output = scroll.show_viewport(ui, |ui, viewport| {
                let (strip_rect, _) =
                    ui.allocate_exact_size(Vec2::new(item_w, total_h), Sense::hover());

                if textures.is_empty() {
                    return;
                }

                let first_vis = (viewport.top() / step_y).floor().max(0.0) as usize;
                let last_vis =
                    ((viewport.bottom() / step_y).ceil().max(0.0) as usize + 1).min(textures.len());

                visible_start = first_vis.saturating_sub(SIDEBAR_PREFETCH_MARGIN);
                visible_end = (last_vis + SIDEBAR_PREFETCH_MARGIN).min(textures.len());

                *tick = tick.wrapping_add(1);
                let cur_tick = *tick;

                // 仅绘制当前可视窗口内的卡片（上千张贴图依然 O(可见数量)）
                for idx in first_vis..last_vis {
                    let desc = &textures[idx];
                    let is_selected = idx == selected_idx;
                    let y = strip_rect.top() + idx as f32 * step_y;
                    let rect =
                        Rect::from_min_size(pos2(strip_rect.left(), y), Vec2::new(item_w, card_h));
                    let resp = ui.interact(
                        rect,
                        ui.scope_id().with(("ab-side", idx)),
                        Sense::click(),
                    );

                    if resp.clicked() {
                        action = Some(SidebarAction::Select(idx));
                    }
                    let is_hovered = resp.hovered();
                    let resp = resp.on_hover_text(format!(
                        "{}\n{} × {} ({})",
                        desc.name, desc.width, desc.height, desc.format_name
                    ));
                    resp.context_menu(|ui| {
                        style_context_menu(ui);
                        if ui.button(lang.copy_image()).clicked() {
                            action = Some(SidebarAction::CopyTexture(idx));
                            ui.close();
                        }
                        if ui.button(lang.export_png()).clicked() {
                            action = Some(SidebarAction::ExportTexture(idx));
                            ui.close();
                        }
                        ui.separator();
                        if ui.button(lang.export_all_png()).clicked() {
                            action = Some(SidebarAction::ExportAllTextures);
                            ui.close();
                        }
                    });

                    let (tex_opt, alpha, is_failed) = if let Some(st) = cache.get_mut(&idx) {
                        st.touch(cur_tick);
                        match st {
                            SidebarThumbState::Loaded {
                                texture, loaded_at, ..
                            } => (Some(texture.clone()), fade_alpha(*loaded_at, &ctx), false),
                            SidebarThumbState::Failed { .. } => (None, 1.0, true),
                        }
                    } else {
                        (None, 0.0, false)
                    };

                    let bg = if is_selected {
                        accent.linear_multiply(0.18)
                    } else if is_hovered {
                        ui.visuals().widgets.hovered.bg_fill.linear_multiply(0.45)
                    } else {
                        Color32::TRANSPARENT
                    };
                    ui.painter().rect_filled(rect, CornerRadius::same(6), bg);

                    let thumb_box = Rect::from_min_size(
                        pos2(rect.left() + 6.0, rect.top() + 6.0),
                        Vec2::new((rect.width() - 12.0).max(8.0), (thumb_h - 6.0).max(8.0)),
                    );

                    if tex_opt.is_some() && desc.is_alpha8() {
                        // Alpha8（如 SDF 字体图集）使用纯黑底避免棋盘格干扰轮廓辨认
                        ui.painter()
                            .rect_filled(thumb_box, CornerRadius::same(2), Color32::BLACK);
                    } else if tex_opt.is_none() || show_checkerboard {
                        paint_checkerboard(ui.painter(), thumb_box, dark_mode, 8.0);
                    } else {
                        ui.painter().rect_filled(
                            thumb_box,
                            CornerRadius::same(2),
                            ui.visuals().faint_bg_color,
                        );
                    }

                    if let Some(tex) = tex_opt.as_ref() {
                        let tsize = tex.resolution_vec2();
                        let fit = fit_rect_in(thumb_box, tsize.x, tsize.y);
                        let tint = Color32::from_white_alpha((alpha * 255.0).round() as u8);
                        ui.painter().image(
                            tex.id(),
                            fit,
                            Rect::from_min_max(pos2(0.0, 0.0), pos2(1.0, 1.0)),
                            tint,
                        );
                    } else if is_failed {
                        // 解码失败时画简洁的斜线空框标记，避免长期停留在加载占位态
                        let muted = ui.visuals().weak_text_color();
                        ui.painter().line_segment(
                            [thumb_box.left_top(), thumb_box.right_bottom()],
                            Stroke::new(1.0, muted.linear_multiply(0.55)),
                        );
                        ui.painter().line_segment(
                            [thumb_box.right_top(), thumb_box.left_bottom()],
                            Stroke::new(1.0, muted.linear_multiply(0.55)),
                        );
                    }

                    let stroke = if is_selected {
                        Stroke::new(2.0, accent)
                    } else {
                        Stroke::new(1.0, ui.visuals().widgets.noninteractive.bg_stroke.color)
                    };
                    ui.painter().rect_stroke(
                        thumb_box,
                        CornerRadius::same(2),
                        stroke,
                        StrokeKind::Outside,
                    );

                    // 精简显示贴图名称，超出宽度截断
                    let label_text = format!("{}. {}", idx + 1, desc.name);
                    let text_pos = pos2(rect.center().x, thumb_box.bottom() + 9.0);
                    let max_text_w = rect.width() - 8.0;
                    let galley = ui.painter().layout(
                        label_text,
                        egui::FontId::proportional(11.0),
                        if is_selected {
                            ui.visuals().strong_text_color()
                        } else {
                            subtle
                        },
                        f32::INFINITY,
                    );
                    let clip = ui.painter().with_clip_rect(Rect::from_center_size(
                        text_pos,
                        Vec2::new(max_text_w, 16.0),
                    ));
                    let draw_x = if galley.size().x <= max_text_w {
                        text_pos.x - galley.size().x * 0.5
                    } else {
                        rect.left() + 4.0
                    };
                    clip.galley(
                        pos2(draw_x, text_pos.y - galley.size().y * 0.5),
                        galley,
                        Color32::WHITE,
                    );
                }
            });
            let _ = output;

            // 先按距离可视中心由近及远收集未缓存的候选贴图，确保优先加载眼前可见项
            let center = (visible_start + visible_end) / 2;
            let mut order: Vec<usize> = (visible_start..visible_end).collect();
            order.sort_by_key(|&i| i.abs_diff(center));
            for idx in order {
                if !cache.contains_key(&idx) {
                    load_candidates.push(idx);
                }
            }
        });

    SidebarStripOutput {
        action,
        visible_start,
        visible_end,
        load_candidates,
    }
}

pub struct BottomStripOutput {
    pub action: Option<BottomAction>,
    pub visible_start: usize,
    pub visible_end: usize,
    pub load_candidates: Vec<(usize, PathBuf)>,
}

/// 底部同目录 AssetBundle 虚拟化横向缩略图栏
pub fn show_bottom_strip(
    root_ui: &mut egui::Ui,
    siblings: &[PathBuf],
    current_idx: usize,
    current_tex_count: Option<usize>,
    cache: &mut HashMap<usize, BottomThumbState>,
    tick: &mut u64,
    scroll_to_current: &mut bool,
    lang: Lang,
    dark_mode: bool,
    show_checkerboard: bool,
) -> BottomStripOutput {
    let ctx = root_ui.ctx().clone();
    let mut action = None;
    let mut visible_start = 0usize;
    let mut visible_end = 0usize;
    let mut load_candidates = Vec::new();
    let accent = ctx.global_style().visuals.selection.bg_fill;

    egui::Panel::bottom("ab_siblings_panel")
        .exact_size(BOTTOM_ITEM_H + 18.0)
        .resizable(false)
        .show(root_ui, |ui| {
            // 让纯横向滚动条直接响应鼠标垂直滚轮
            ui.style_mut().always_scroll_the_only_direction = true;

            let total_w = (siblings.len() as f32 * BOTTOM_STEP - BOTTOM_ITEM_GAP).max(0.0);
            let mut scroll = egui::ScrollArea::horizontal()
                .auto_shrink([false, false])
                .scroll_bar_visibility(egui::scroll_area::ScrollBarVisibility::VisibleWhenNeeded);

            if *scroll_to_current {
                let target_x = current_idx as f32 * BOTTOM_STEP;
                let view_w = ui.available_width();
                // 钳制到合法滚动范围，防止接近末尾时下发越界偏移触发回弹抽动
                let max_offset = (total_w - view_w).max(0.0);
                let desired = (target_x - (view_w - BOTTOM_ITEM_W) * 0.5).clamp(0.0, max_offset);
                scroll = scroll.horizontal_scroll_offset(desired);
                *scroll_to_current = false;
            }

            let output = scroll.show_viewport(ui, |ui, viewport| {
                let (strip_rect, _) = ui.allocate_exact_size(
                    Vec2::new(total_w, BOTTOM_ITEM_H + 4.0),
                    Sense::hover(),
                );

                if siblings.is_empty() {
                    return;
                }

                let first_vis = (viewport.left() / BOTTOM_STEP).floor().max(0.0) as usize;
                let last_vis =
                    ((viewport.right() / BOTTOM_STEP).ceil().max(0.0) as usize + 1).min(siblings.len());

                visible_start = first_vis.saturating_sub(BOTTOM_PREFETCH_MARGIN);
                visible_end = (last_vis + BOTTOM_PREFETCH_MARGIN).min(siblings.len());

                *tick = tick.wrapping_add(1);
                let cur_tick = *tick;

                // 仅绘制当前可视窗口内的卡片（1700+ 文件目录依然 O(可见数量)）
                for idx in first_vis..last_vis {
                    let path = &siblings[idx];
                    let x = strip_rect.left() + idx as f32 * BOTTOM_STEP;
                    let card_rect = Rect::from_min_size(
                        pos2(x, strip_rect.top() + 2.0),
                        Vec2::new(BOTTOM_ITEM_W, BOTTOM_ITEM_H),
                    );
                    let resp = ui.interact(
                        card_rect,
                        ui.scope_id().with(("ab-sib", idx)),
                        Sense::click(),
                    );
                    if resp.clicked() {
                        action = Some(BottomAction::Select(idx));
                    }

                    let file_name = path
                        .file_name()
                        .map(|n| n.to_string_lossy().into_owned())
                        .unwrap_or_default();
                    let is_hovered = resp.hovered();
                    let resp = resp.on_hover_text(&file_name);

                    let known_tex_count = if idx == current_idx {
                        current_tex_count.or_else(|| match cache.get(&idx) {
                            Some(BottomThumbState::Loaded { texture_count, .. }) => {
                                Some(*texture_count)
                            }
                            _ => None,
                        })
                    } else {
                        match cache.get(&idx) {
                            Some(BottomThumbState::Loaded { texture_count, .. }) => {
                                Some(*texture_count)
                            }
                            _ => None,
                        }
                    };
                    let is_failed = matches!(cache.get(&idx), Some(BottomThumbState::Failed { .. }));
                    let can_export_single = !is_failed && !matches!(known_tex_count, Some(0));
                    let can_export_all = known_tex_count.is_some_and(|c| c > 1);

                    resp.context_menu(|ui| {
                        style_context_menu(ui);
                        if ui
                            .add_enabled(can_export_single, egui::Button::new(lang.copy_image()))
                            .clicked()
                        {
                            action = Some(BottomAction::CopyFirstTexture(idx));
                            ui.close();
                        }
                        if ui
                            .add_enabled(can_export_single, egui::Button::new(lang.export_png()))
                            .clicked()
                        {
                            action = Some(BottomAction::ExportFirstTexture(idx));
                            ui.close();
                        }
                        if can_export_all {
                            ui.separator();
                            if ui.button(lang.export_all_png()).clicked() {
                                action = Some(BottomAction::ExportAllTextures(idx));
                                ui.close();
                            }
                        }
                    });

                    let is_selected = idx == current_idx;

                    // 给多图堆叠卡片留出右上方偏移空间
                    let thumb_area = Rect::from_min_size(
                        pos2(card_rect.left() + 8.0, card_rect.top() + 7.0),
                        Vec2::new(BOTTOM_ITEM_W - 18.0, BOTTOM_ITEM_H - 28.0),
                    );

                    let (tex_count, is_alpha8, tex_opt, alpha) = if let Some(st) = cache.get_mut(&idx) {
                        st.touch(cur_tick);
                        match st {
                            BottomThumbState::Loaded {
                                texture_count,
                                is_alpha8,
                                texture,
                                loaded_at,
                                ..
                            } => {
                                let a = fade_alpha(*loaded_at, &ctx);
                                (*texture_count, *is_alpha8, texture.as_ref(), a)
                            }
                            BottomThumbState::Failed { .. } => (0, false, None, 1.0),
                        }
                    } else {
                        (0, false, None, 0.0)
                    };

                    if is_selected {
                        ui.painter().rect_filled(
                            card_rect,
                            CornerRadius::same(6),
                            accent.linear_multiply(0.18),
                        );
                    } else if is_hovered {
                        ui.painter().rect_filled(
                            card_rect,
                            CornerRadius::same(6),
                            ui.visuals().widgets.hovered.bg_fill.linear_multiply(0.45),
                        );
                    }

                    // 多图 AB：在主缩略图背后绘制两层错位叠放卡片，直观表示堆叠
                    let border_col = if is_selected {
                        accent
                    } else {
                        ui.visuals().widgets.noninteractive.bg_stroke.color
                    };
                    if tex_count > 1 {
                        let back_fill = if dark_mode {
                            Color32::from_gray(52)
                        } else {
                            Color32::from_gray(222)
                        };
                        let mid_fill = if dark_mode {
                            Color32::from_gray(64)
                        } else {
                            Color32::from_gray(238)
                        };
                        let layer2 = thumb_area.translate(Vec2::new(6.0, -5.0));
                        let layer1 = thumb_area.translate(Vec2::new(3.0, -2.5));
                        ui.painter().rect_filled(layer2, CornerRadius::same(2), back_fill);
                        ui.painter().rect_stroke(
                            layer2,
                            CornerRadius::same(2),
                            Stroke::new(1.0, border_col.linear_multiply(0.65)),
                            StrokeKind::Outside,
                        );
                        ui.painter().rect_filled(layer1, CornerRadius::same(2), mid_fill);
                        ui.painter().rect_stroke(
                            layer1,
                            CornerRadius::same(2),
                            Stroke::new(1.0, border_col.linear_multiply(0.8)),
                            StrokeKind::Outside,
                        );
                    }

                    // 未加载完成时保持透明棋盘格占位；已加载后 Alpha8 用黑底，其余按设置决定
                    if tex_opt.is_some() && is_alpha8 {
                        ui.painter().rect_filled(thumb_area, CornerRadius::same(2), Color32::BLACK);
                    } else if tex_opt.is_none() || show_checkerboard {
                        paint_checkerboard(ui.painter(), thumb_area, dark_mode, 7.0);
                    } else {
                        ui.painter()
                            .rect_filled(thumb_area, CornerRadius::same(2), ui.visuals().faint_bg_color);
                    }

                    if let Some(tex) = tex_opt {
                        let tsize = tex.resolution_vec2();
                        let fit = fit_rect_in(thumb_area, tsize.x, tsize.y);
                        let tint = Color32::from_white_alpha((alpha * 255.0).round() as u8);
                        ui.painter().image(
                            tex.id(),
                            fit,
                            Rect::from_min_max(pos2(0.0, 0.0), pos2(1.0, 1.0)),
                            tint,
                        );
                    } else if cache.contains_key(&idx) {
                        // 已完成探测但无 Texture2D：画简洁的斜线/空框标记
                        let muted = ui.visuals().weak_text_color();
                        ui.painter().line_segment(
                            [thumb_area.left_top(), thumb_area.right_bottom()],
                            Stroke::new(1.0, muted.linear_multiply(0.55)),
                        );
                        ui.painter().line_segment(
                            [thumb_area.right_top(), thumb_area.left_bottom()],
                            Stroke::new(1.0, muted.linear_multiply(0.55)),
                        );
                    }

                    ui.painter().rect_stroke(
                        thumb_area,
                        CornerRadius::same(2),
                        Stroke::new(if is_selected { 2.0 } else { 1.0 }, border_col),
                        StrokeKind::Outside,
                    );

                    // 文件名（去掉常见扩展名更清爽，过长截断）
                    let short_name = strip_bundle_ext(&file_name);
                    let label_rect = Rect::from_min_max(
                        pos2(card_rect.left() + 3.0, thumb_area.bottom() + 2.0),
                        pos2(card_rect.right() - 3.0, card_rect.bottom() - 2.0),
                    );
                    let galley = ui.painter().layout(
                        short_name.to_owned(),
                        egui::FontId::proportional(10.5),
                        if is_selected {
                            ui.visuals().strong_text_color()
                        } else {
                            ui.visuals().weak_text_color()
                        },
                        f32::INFINITY,
                    );
                    let clip = ui.painter().with_clip_rect(label_rect);
                    let draw_x = if galley.size().x <= label_rect.width() {
                        label_rect.center().x - galley.size().x * 0.5
                    } else {
                        label_rect.left()
                    };
                    clip.galley(
                        pos2(draw_x, label_rect.center().y - galley.size().y * 0.5),
                        galley,
                        Color32::WHITE,
                    );
                }
            });
            let _ = output;

            // 先按距离可视中心由近及远收集未缓存的候选文件，确保优先加载眼前相邻的 AB
            let center = (visible_start + visible_end) / 2;
            let mut order: Vec<usize> = (visible_start..visible_end).collect();
            order.sort_by_key(|&i| i.abs_diff(center));
            for idx in order {
                if !cache.contains_key(&idx) {
                    load_candidates.push((idx, siblings[idx].clone()));
                }
            }
        });

    BottomStripOutput {
        action,
        visible_start,
        visible_end,
        load_candidates,
    }
}

fn fit_rect_in(bounds: Rect, w: f32, h: f32) -> Rect {
    if w <= 0.0 || h <= 0.0 {
        return bounds;
    }
    let scale = (bounds.width() / w).min(bounds.height() / h);
    let size = Vec2::new(w * scale, h * scale);
    Rect::from_center_size(bounds.center(), size)
}

fn strip_bundle_ext(name: &str) -> &str {
    for ext in [".assetbundle", ".unity3d", ".bundle", ".ab"] {
        // 使用 UTF-8 边界安全的切片，避免中文/日文等多字节文件名触发 panic
        if let Some(split) = name.len().checked_sub(ext.len()) {
            if split > 0 {
                if let (Some(stem), Some(suffix)) = (name.get(..split), name.get(split..)) {
                    if suffix.eq_ignore_ascii_case(ext) {
                        return stem;
                    }
                }
            }
        }
    }
    name
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn strip_bundle_ext_handles_multibyte_filenames() {
        assert_eq!(strip_bundle_ext("测试.ab"), "测试");
        assert_eq!(strip_bundle_ext("日本語テスト.bundle"), "日本語テスト");
        assert_eq!(strip_bundle_ext("啊.AB"), "啊");
        assert_eq!(strip_bundle_ext(".ab"), ".ab");
        // 不会在多字节字符中间切片 panic
        assert_eq!(strip_bundle_ext("一二三四五"), "一二三四五");
        assert_eq!(strip_bundle_ext("テスト"), "テスト");
    }

    #[test]
    fn evict_sidebar_lru_keeps_selected_and_visible_entries() {
        let mut cache = HashMap::new();
        // 填入 SIDEBAR_LRU_CAP + 5 项，其中 0..=4 是最久未用的
        for i in 0..(SIDEBAR_LRU_CAP + 5) {
            cache.insert(
                i,
                SidebarThumbState::Failed {
                    last_used: i as u64,
                },
            );
        }
        // selected_idx = 0, 可见区 = 1..3，应保留 0, 1, 2 并淘汰 3, 4, 5, 6, 7
        let mut evicted = evict_sidebar_lru(&mut cache, 1, 3, 0);
        evicted.sort_unstable();
        assert_eq!(evicted, vec![3, 4, 5, 6, 7]);
        assert_eq!(cache.len(), SIDEBAR_LRU_CAP);
        assert!(cache.contains_key(&0));
        assert!(cache.contains_key(&1));
        assert!(cache.contains_key(&2));
    }
}
