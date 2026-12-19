#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod i18n;
mod loader;
mod properties;
mod strips;
mod viewer;

use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::time::Instant;

use ab_core::{BundleMetadata, TextureDescriptor, encode_png, resize_fit_premul};
use eframe::egui::{self, Color32, ColorImage, Key, Rect, TextureOptions, Vec2};

use i18n::Lang;
use loader::{BOTTOM_THUMB_MAX, BottomEvent, LoaderHandle, PrimaryEvent, scan_sibling_bundles};
use properties::show_properties_window;
use strips::{BottomThumbState, SidebarThumb, evict_bottom_lru, show_bottom_strip, show_sidebar_strip};
use viewer::{
    ActiveTexture, ImageTransform, compute_fit_zoom, paint_checkerboard, paint_transformed_texture,
};

struct Toast {
    text: String,
    expires_at: Instant,
    is_error: bool,
}

struct ViewerApp {
    lang: Lang,
    loader: LoaderHandle,
    clipboard: Option<arboard::Clipboard>,

    // 目录与当前文件状态
    siblings: Vec<PathBuf>,
    current_ab_idx: usize,
    current_dir: Option<PathBuf>,
    current_path: Option<PathBuf>,
    dir_generation: u64,
    primary_generation: u64,

    // 当前 AB 内容
    loading_meta: bool,
    load_error: Option<String>,
    metadata: Option<BundleMetadata>,
    textures: Vec<TextureDescriptor>,
    selected_tex_idx: usize,
    active_tex: Option<ActiveTexture>,
    active_tex_error: Option<String>,

    // 视图状态
    zoom: f32,
    pan: Vec2,
    fit_mode: bool,
    transform: ImageTransform,
    last_canvas_size: Vec2,

    // 缩略图缓存
    sidebar_thumbs: HashMap<usize, SidebarThumb>,
    bottom_cache: HashMap<usize, BottomThumbState>,
    lru_tick: u64,
    scroll_bottom_to_current: bool,
    last_scheduled_range: (u64, usize, usize),

    // UI 浮层
    show_properties: bool,
    toast: Option<Toast>,
}

impl ViewerApp {
    fn new(cc: &eframe::CreationContext<'_>, initial_path: Option<PathBuf>) -> Self {
        let loader = LoaderHandle::spawn(cc.egui_ctx.clone());
        // 保持 Clipboard 实例随应用存活，防止 Linux X11/Wayland 退出作用域后剪贴板内容丢失
        let clipboard = arboard::Clipboard::new().ok();

        let mut app = Self {
            lang: Lang::detect(),
            loader,
            clipboard,
            siblings: Vec::new(),
            current_ab_idx: 0,
            current_dir: None,
            current_path: None,
            dir_generation: 0,
            primary_generation: 0,
            loading_meta: false,
            load_error: None,
            metadata: None,
            textures: Vec::new(),
            selected_tex_idx: 0,
            active_tex: None,
            active_tex_error: None,
            zoom: 1.0,
            pan: Vec2::ZERO,
            fit_mode: true,
            transform: ImageTransform::default(),
            last_canvas_size: Vec2::ZERO,
            sidebar_thumbs: HashMap::new(),
            bottom_cache: HashMap::new(),
            lru_tick: 0,
            scroll_bottom_to_current: false,
            last_scheduled_range: (u64::MAX, 0, 0),
            show_properties: false,
            toast: None,
        };

        if let Some(path) = initial_path {
            app.open_path(path, &cc.egui_ctx);
        }
        app
    }

    fn set_toast(&mut self, text: impl Into<String>, is_error: bool) {
        self.toast = Some(Toast {
            text: text.into(),
            expires_at: Instant::now() + std::time::Duration::from_secs(if is_error { 4 } else { 2 }),
            is_error,
        });
    }

    fn open_path(&mut self, path: PathBuf, ctx: &egui::Context) {
        let new_dir = path.parent().map(Path::to_path_buf);
        let dir_changed = new_dir != self.current_dir;

        if dir_changed {
            self.current_dir = new_dir;
            let (siblings, idx) = scan_sibling_bundles(&path);
            self.siblings = siblings;
            self.current_ab_idx = idx;
            self.dir_generation = self.dir_generation.wrapping_add(1);
            self.bottom_cache.clear();
            self.last_scheduled_range = (u64::MAX, 0, 0);
            self.loader.reset_bottom_dir(self.dir_generation);
            self.scroll_bottom_to_current = true;
        } else if let Some(idx) = self.siblings.iter().position(|p| p == &path) {
            self.current_ab_idx = idx;
            self.scroll_bottom_to_current = true;
        }

        self.start_loading_current(path, ctx);
    }

    fn select_sibling(&mut self, idx: usize, ctx: &egui::Context) {
        if idx >= self.siblings.len() || idx == self.current_ab_idx {
            return;
        }
        self.current_ab_idx = idx;
        self.scroll_bottom_to_current = true;
        let path = self.siblings[idx].clone();
        self.start_loading_current(path, ctx);
    }

    fn start_loading_current(&mut self, path: PathBuf, ctx: &egui::Context) {
        self.primary_generation = self.primary_generation.wrapping_add(1);
        self.current_path = Some(path.clone());
        self.loading_meta = true;
        self.load_error = None;
        self.metadata = None;
        self.textures.clear();
        self.selected_tex_idx = 0;
        self.active_tex = None;
        self.active_tex_error = None;
        self.sidebar_thumbs.clear();
        self.transform = ImageTransform::default();
        self.fit_mode = true;
        self.pan = Vec2::ZERO;

        let title = match path.file_name() {
            Some(name) => format!("{} — {}", name.to_string_lossy(), self.lang.app_title()),
            None => self.lang.app_title().to_owned(),
        };
        ctx.send_viewport_cmd(egui::ViewportCommand::Title(title));
        self.loader.open_bundle(self.primary_generation, path);
    }

    fn select_inner_texture(&mut self, idx: usize) {
        if idx >= self.textures.len() || idx == self.selected_tex_idx {
            return;
        }
        self.selected_tex_idx = idx;
        self.active_tex = None;
        self.active_tex_error = None;
        self.transform = ImageTransform::default();
        self.fit_mode = true;
        self.pan = Vec2::ZERO;
        self.loader.request_texture(self.primary_generation, idx);
    }

    fn update_fit_zoom(&mut self) {
        if let Some(active) = self.active_tex.as_ref() {
            let (ow, oh) = self
                .transform
                .oriented_size(active.decoded.width, active.decoded.height);
            self.zoom = compute_fit_zoom(self.last_canvas_size, ow, oh);
            self.pan = Vec2::ZERO;
        }
    }

    fn zoom_by_factor(&mut self, factor: f32, anchor_rel: Vec2) {
        let old_zoom = self.zoom;
        let new_zoom = (old_zoom * factor).clamp(0.05, 32.0);
        if (new_zoom - old_zoom).abs() < f32::EPSILON {
            return;
        }
        let ratio = new_zoom / old_zoom;
        self.pan = anchor_rel - (anchor_rel - self.pan) * ratio;
        self.zoom = new_zoom;
        self.fit_mode = false;
    }

    fn copy_current_image(&mut self) {
        let Some(active) = self.active_tex.as_ref() else {
            return;
        };
        let (w, h, rgba) = self.transform.apply_to_straight_rgba(
            active.decoded.width,
            active.decoded.height,
            &active.decoded.straight_rgba,
        );
        if self.clipboard.is_none() {
            self.clipboard = arboard::Clipboard::new().ok();
        }
        let Some(cb) = self.clipboard.as_mut() else {
            self.set_toast(self.lang.err_copy("clipboard unavailable"), true);
            return;
        };
        let img_data = arboard::ImageData {
            width: w as usize,
            height: h as usize,
            bytes: std::borrow::Cow::Owned(rgba),
        };
        match cb.set_image(img_data) {
            Ok(()) => self.set_toast(self.lang.copied(), false),
            Err(err) => self.set_toast(self.lang.err_copy(&err.to_string()), true),
        }
    }

    fn export_current_png(&mut self) {
        let Some(active) = self.active_tex.as_ref() else {
            return;
        };
        let default_name = self
            .textures
            .get(self.selected_tex_idx)
            .map(|t| format!("{}.png", sanitize_filename(&t.name)))
            .unwrap_or_else(|| "texture.png".to_owned());

        let mut dialog = rfd::FileDialog::new()
            .add_filter(self.lang.png_filter_name(), &["png"])
            .set_file_name(&default_name);
        if let Some(dir) = self.current_dir.as_ref() {
            dialog = dialog.set_directory(dir);
        }

        let Some(save_path) = dialog.save_file() else {
            return;
        };

        let (w, h, rgba) = self.transform.apply_to_straight_rgba(
            active.decoded.width,
            active.decoded.height,
            &active.decoded.straight_rgba,
        );
        match encode_png(w, h, &rgba).map_err(|e| e.to_string()).and_then(|bytes| {
            std::fs::write(&save_path, bytes).map_err(|e| e.to_string())
        }) {
            Ok(()) => self.set_toast(self.lang.exported(), false),
            Err(err) => self.set_toast(self.lang.err_export(&err), true),
        }
    }

    fn open_file_dialog(&mut self, ctx: &egui::Context) {
        let mut dialog = rfd::FileDialog::new().add_filter(
            self.lang.file_filter_name(),
            &["ab", "bundle", "unity3d", "assetbundle"],
        );
        if let Some(dir) = self.current_dir.as_ref() {
            dialog = dialog.set_directory(dir);
        }
        if let Some(path) = dialog.pick_file() {
            self.open_path(path, ctx);
        }
    }

    fn drain_events(&mut self, ctx: &egui::Context) {
        while let Ok(ev) = self.loader.primary_rx.try_recv() {
            match ev {
                PrimaryEvent::MetaLoaded {
                    generation,
                    metadata,
                    textures,
                } => {
                    if generation != self.primary_generation {
                        continue;
                    }
                    self.loading_meta = false;
                    self.load_error = None;
                    let is_empty = textures.is_empty();
                    self.metadata = Some(metadata);
                    self.textures = textures;
                    if is_empty && !self.bottom_cache.contains_key(&self.current_ab_idx) {
                        self.lru_tick = self.lru_tick.wrapping_add(1);
                        self.bottom_cache.insert(
                            self.current_ab_idx,
                            BottomThumbState::Loaded {
                                texture_count: 0,
                                texture: None,
                                loaded_at: Instant::now(),
                                last_used: self.lru_tick,
                            },
                        );
                    }
                }
                PrimaryEvent::TextureDecoded {
                    generation,
                    index,
                    decoded,
                } => {
                    if generation != self.primary_generation || index != self.selected_tex_idx {
                        continue;
                    }
                    // 复用当前 AB 第 0 张已解码图像作为底部条缩略图，避免后台线程重复解析同一文件
                    if index == 0 && !self.bottom_cache.contains_key(&self.current_ab_idx) {
                        let thumb = resize_fit_premul(
                            &decoded.straight_rgba,
                            decoded.width,
                            decoded.height,
                            BOTTOM_THUMB_MAX,
                        );
                        let color_img = ColorImage::from_rgba_premultiplied(
                            [thumb.width as usize, thumb.height as usize],
                            &thumb.rgba,
                        );
                        let tex = ctx.load_texture(
                            format!("ab-bot-{}-{}", self.dir_generation, self.current_ab_idx),
                            color_img,
                            TextureOptions::LINEAR,
                        );
                        self.lru_tick = self.lru_tick.wrapping_add(1);
                        self.bottom_cache.insert(
                            self.current_ab_idx,
                            BottomThumbState::Loaded {
                                texture_count: self.textures.len(),
                                texture: Some(tex),
                                loaded_at: Instant::now(),
                                last_used: self.lru_tick,
                            },
                        );
                    }
                    self.active_tex = Some(ActiveTexture::new(decoded));
                    self.active_tex_error = None;
                    if self.fit_mode {
                        self.update_fit_zoom();
                    }
                }
                PrimaryEvent::SidebarThumb {
                    generation,
                    index,
                    image,
                } => {
                    if generation != self.primary_generation {
                        continue;
                    }
                    let color_img = ColorImage::from_rgba_premultiplied(
                        [image.width as usize, image.height as usize],
                        &image.rgba,
                    );
                    let tex = ctx.load_texture(
                        format!("ab-side-{generation}-{index}"),
                        color_img,
                        TextureOptions::LINEAR,
                    );
                    self.sidebar_thumbs.insert(
                        index,
                        SidebarThumb {
                            texture: tex,
                            loaded_at: Instant::now(),
                        },
                    );
                }
                PrimaryEvent::LoadFailed {
                    generation,
                    error,
                } => {
                    if generation != self.primary_generation {
                        continue;
                    }
                    self.loading_meta = false;
                    self.load_error = Some(self.lang.err_open(&error));
                }
                PrimaryEvent::TextureDecodeFailed {
                    generation,
                    index,
                    error,
                } => {
                    if generation != self.primary_generation || index != self.selected_tex_idx {
                        continue;
                    }
                    self.active_tex_error = Some(error);
                }
            }
        }

        while let Ok(ev) = self.loader.bottom_rx.try_recv() {
            match ev {
                BottomEvent::Loaded {
                    dir_generation,
                    index,
                    texture_count,
                    thumbnail,
                } => {
                    if dir_generation != self.dir_generation {
                        continue;
                    }
                    self.lru_tick = self.lru_tick.wrapping_add(1);
                    let tex = thumbnail.map(|img| {
                        let color_img = ColorImage::from_rgba_premultiplied(
                            [img.width as usize, img.height as usize],
                            &img.rgba,
                        );
                        ctx.load_texture(
                            format!("ab-bot-{dir_generation}-{index}"),
                            color_img,
                            TextureOptions::LINEAR,
                        )
                    });
                    self.bottom_cache.insert(
                        index,
                        BottomThumbState::Loaded {
                            texture_count,
                            texture: tex,
                            loaded_at: Instant::now(),
                            last_used: self.lru_tick,
                        },
                    );
                }
                BottomEvent::Failed {
                    dir_generation,
                    index,
                } => {
                    if dir_generation != self.dir_generation {
                        continue;
                    }
                    self.lru_tick = self.lru_tick.wrapping_add(1);
                    self.bottom_cache.insert(
                        index,
                        BottomThumbState::Failed {
                            last_used: self.lru_tick,
                        },
                    );
                }
            }
        }
    }

    fn handle_shortcuts_and_drops(&mut self, ctx: &egui::Context) {
        // 拖拽文件打开
        let dropped = ctx.input(|i| i.raw.dropped_files.clone());
        if let Some(first) = dropped.into_iter().next() {
            let path = first.path();
            if !path.as_os_str().is_empty() {
                self.open_path(path.to_path_buf(), ctx);
            }
        }

        if ctx.egui_wants_keyboard_input() {
            return;
        }

        let (
            open_pressed,
            copy_pressed,
            save_pressed,
            left,
            right,
            up,
            down,
            rot_cw,
            rot_ccw,
            flip_h,
            flip_v,
            zoom_in,
            zoom_out,
            fit_pressed,
            actual_pressed,
            info_pressed,
        ) = ctx.input(|i| {
            let cmd = i.modifiers.command || i.modifiers.ctrl;
            (
                cmd && i.key_pressed(Key::O),
                cmd && i.key_pressed(Key::C),
                cmd && i.key_pressed(Key::S),
                i.key_pressed(Key::ArrowLeft),
                i.key_pressed(Key::ArrowRight),
                i.key_pressed(Key::ArrowUp),
                i.key_pressed(Key::ArrowDown),
                i.key_pressed(Key::R) && !i.modifiers.shift && !cmd,
                i.key_pressed(Key::R) && i.modifiers.shift && !cmd,
                i.key_pressed(Key::H) && !cmd,
                i.key_pressed(Key::V) && !cmd,
                i.key_pressed(Key::Plus) || i.key_pressed(Key::Equals),
                i.key_pressed(Key::Minus),
                i.key_pressed(Key::Num0),
                i.key_pressed(Key::Num1),
                i.key_pressed(Key::I) && !cmd,
            )
        });

        if open_pressed {
            self.open_file_dialog(ctx);
        }
        if copy_pressed {
            self.copy_current_image();
        }
        if save_pressed {
            self.export_current_png();
        }
        if left && self.current_ab_idx > 0 {
            self.select_sibling(self.current_ab_idx - 1, ctx);
        }
        if right && self.current_ab_idx + 1 < self.siblings.len() {
            self.select_sibling(self.current_ab_idx + 1, ctx);
        }
        if up && self.selected_tex_idx > 0 {
            self.select_inner_texture(self.selected_tex_idx - 1);
        }
        if down && self.selected_tex_idx + 1 < self.textures.len() {
            self.select_inner_texture(self.selected_tex_idx + 1);
        }
        if rot_cw {
            self.transform.rotate_cw();
            if self.fit_mode {
                self.update_fit_zoom();
            }
        }
        if rot_ccw {
            self.transform.rotate_ccw();
            if self.fit_mode {
                self.update_fit_zoom();
            }
        }
        if flip_h {
            self.transform.toggle_flip_h();
        }
        if flip_v {
            self.transform.toggle_flip_v();
        }
        if zoom_in {
            self.zoom_by_factor(1.25, Vec2::ZERO);
        }
        if zoom_out {
            self.zoom_by_factor(0.8, Vec2::ZERO);
        }
        if fit_pressed {
            self.fit_mode = true;
            self.update_fit_zoom();
        }
        if actual_pressed {
            self.fit_mode = false;
            self.zoom = 1.0;
            self.pan = Vec2::ZERO;
        }
        if info_pressed && self.metadata.is_some() {
            self.show_properties = !self.show_properties;
        }
    }

    fn show_toolbar(&mut self, root_ui: &mut egui::Ui) {
        let ctx = root_ui.ctx().clone();
        egui::Panel::top("ab_toolbar").show(root_ui, |ui| {
            ui.horizontal(|ui| {
                if ui.button(self.lang.open_file()).clicked() {
                    self.open_file_dialog(&ctx);
                }

                if self.siblings.len() > 1 {
                    ui.separator();
                    let prev_btn = ui
                        .add_enabled(self.current_ab_idx > 0, egui::Button::new("◀"))
                        .on_hover_text(self.lang.prev_ab());
                    if prev_btn.clicked() {
                        self.select_sibling(self.current_ab_idx - 1, &ctx);
                    }
                    ui.label(format!(
                        "{} / {}",
                        self.current_ab_idx + 1,
                        self.siblings.len()
                    ));
                    let next_btn = ui
                        .add_enabled(
                            self.current_ab_idx + 1 < self.siblings.len(),
                            egui::Button::new("▶"),
                        )
                        .on_hover_text(self.lang.next_ab());
                    if next_btn.clicked() {
                        self.select_sibling(self.current_ab_idx + 1, &ctx);
                    }
                }

                if self.active_tex.is_some() {
                    ui.separator();
                    if ui.button("↺").on_hover_text(self.lang.rotate_ccw()).clicked() {
                        self.transform.rotate_ccw();
                        if self.fit_mode {
                            self.update_fit_zoom();
                        }
                    }
                    if ui.button("↻").on_hover_text(self.lang.rotate_cw()).clicked() {
                        self.transform.rotate_cw();
                        if self.fit_mode {
                            self.update_fit_zoom();
                        }
                    }
                    if ui.button("⇄").on_hover_text(self.lang.flip_h()).clicked() {
                        self.transform.toggle_flip_h();
                    }
                    if ui.button("⇅").on_hover_text(self.lang.flip_v()).clicked() {
                        self.transform.toggle_flip_v();
                    }

                    ui.separator();
                    if ui.button("−").on_hover_text(self.lang.zoom_out()).clicked() {
                        self.zoom_by_factor(0.8, Vec2::ZERO);
                    }
                    ui.label(format!("{:.0}%", self.zoom * 100.0));
                    if ui.button("+").on_hover_text(self.lang.zoom_in()).clicked() {
                        self.zoom_by_factor(1.25, Vec2::ZERO);
                    }
                    if ui.button(self.lang.fit_window()).clicked() {
                        self.fit_mode = true;
                        self.update_fit_zoom();
                    }
                    if ui.button(self.lang.actual_size()).clicked() {
                        self.fit_mode = false;
                        self.zoom = 1.0;
                        self.pan = Vec2::ZERO;
                    }
                }

                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    let lang_label = match self.lang {
                        Lang::Zh => "EN",
                        Lang::En => "中文",
                    };
                    if ui
                        .button(lang_label)
                        .on_hover_text(self.lang.lang_toggle_tooltip())
                        .clicked()
                    {
                        self.lang = match self.lang {
                            Lang::Zh => Lang::En,
                            Lang::En => Lang::Zh,
                        };
                    }
                    if self.metadata.is_some() {
                        if ui
                            .selectable_label(self.show_properties, self.lang.properties())
                            .clicked()
                        {
                            self.show_properties = !self.show_properties;
                        }
                    }
                    if let Some(desc) = self.textures.get(self.selected_tex_idx) {
                        ui.separator();
                        ui.weak(format!(
                            "{} × {} · {}",
                            desc.width, desc.height, desc.format_name
                        ));
                    }
                });
            });
        });
    }

    fn show_canvas(&mut self, root_ui: &mut egui::Ui, dark_mode: bool) {
        let ctx = root_ui.ctx().clone();
        egui::CentralPanel::default()
            .frame(egui::Frame::NONE.fill(ctx.global_style().visuals.panel_fill))
            .show(root_ui, |ui| {
                let rect = ui.available_rect_before_wrap();
                let size_changed = (rect.size() - self.last_canvas_size).length_sq() > 1.0;
                self.last_canvas_size = rect.size();
                if size_changed && self.fit_mode {
                    self.update_fit_zoom();
                }

                let response = ui.allocate_rect(rect, egui::Sense::click_and_drag());

                // 滚轮围绕鼠标光标平滑缩放
                if response.hovered() && self.active_tex.is_some() {
                    let (scroll_y, pointer) = ctx.input(|i| {
                        (i.smooth_scroll_delta.y, i.pointer.hover_pos())
                    });
                    if scroll_y.abs() > 0.01 {
                        let factor = (1.0018_f32).powf(scroll_y).clamp(0.5, 2.0);
                        let anchor = pointer
                            .map(|p| p - rect.center())
                            .unwrap_or(Vec2::ZERO);
                        self.zoom_by_factor(factor, anchor);
                    }
                }

                // 拖拽平移
                if response.dragged_by(egui::PointerButton::Primary) && self.active_tex.is_some() {
                    self.pan += response.drag_delta();
                    self.fit_mode = false;
                }

                // 双击在适应窗口与 100% 间切换
                if response.double_clicked() && self.active_tex.is_some() {
                    if self.fit_mode {
                        self.fit_mode = false;
                        self.zoom = 1.0;
                        self.pan = Vec2::ZERO;
                    } else {
                        self.fit_mode = true;
                        self.update_fit_zoom();
                    }
                }

                // 绘制内容
                let painter = ui.painter().with_clip_rect(rect);
                if self.current_path.is_none() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.no_file_hint(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                } else if let Some(err) = self.load_error.as_deref() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        err,
                        egui::FontId::proportional(14.0),
                        ui.visuals().error_fg_color,
                    );
                } else if self.loading_meta {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.loading(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                } else if self.textures.is_empty() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.no_texture_hint(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                } else if let Some(err) = self.active_tex_error.as_deref() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        err,
                        egui::FontId::proportional(14.0),
                        ui.visuals().error_fg_color,
                    );
                } else if let Some(active) = self.active_tex.as_mut() {
                    let (ow, oh) = self
                        .transform
                        .oriented_size(active.decoded.width, active.decoded.height);
                    let display_size = Vec2::new(ow as f32 * self.zoom, oh as f32 * self.zoom);
                    let img_rect = Rect::from_center_size(rect.center() + self.pan, display_size);

                    // 仅在图像区域内铺透明棋盘格，清晰区分透明贴图与背景
                    paint_checkerboard(&painter, img_rect, dark_mode, 12.0);

                    let ppp = ctx.pixels_per_point();
                    let phys_w = display_size.x * ppp;
                    let phys_h = display_size.y * ppp;
                    let tex_handle =
                        active.texture_for_display(&ctx, phys_w, phys_h, self.zoom);
                    paint_transformed_texture(
                        &painter,
                        img_rect,
                        tex_handle,
                        self.transform,
                        Color32::WHITE,
                    );
                } else {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.loading(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                }

                // 右键菜单
                if self.current_path.is_some() {
                    response.context_menu(|ui| {
                        let has_image = self.active_tex.is_some();
                        if ui
                            .add_enabled(has_image, egui::Button::new(self.lang.copy_image()))
                            .clicked()
                        {
                            self.copy_current_image();
                            ui.close();
                        }
                        if ui
                            .add_enabled(has_image, egui::Button::new(self.lang.export_png()))
                            .clicked()
                        {
                            self.export_current_png();
                            ui.close();
                        }
                        ui.separator();
                        if ui
                            .add_enabled(
                                self.metadata.is_some(),
                                egui::Button::new(self.lang.properties_ellipsis()),
                            )
                            .clicked()
                        {
                            self.show_properties = true;
                            ui.close();
                        }
                    });
                }

                // 轻提示 Toast
                if let Some(toast) = self.toast.as_ref() {
                    if Instant::now() < toast.expires_at {
                        ctx.request_repaint();
                        let bg = if toast.is_error {
                            Color32::from_rgba_unmultiplied(180, 48, 48, 225)
                        } else if dark_mode {
                            Color32::from_rgba_unmultiplied(40, 40, 44, 225)
                        } else {
                            Color32::from_rgba_unmultiplied(32, 32, 36, 215)
                        };
                        let pos = egui::pos2(rect.center().x, rect.bottom() - 28.0);
                        let galley = painter.layout_no_wrap(
                            toast.text.clone(),
                            egui::FontId::proportional(12.5),
                            Color32::WHITE,
                        );
                        let pill = Rect::from_center_size(
                            pos,
                            galley.size() + Vec2::new(22.0, 12.0),
                        );
                        painter.rect_filled(pill, egui::CornerRadius::same(16), bg);
                        painter.galley(pill.center() - galley.size() * 0.5, galley, Color32::WHITE);
                    } else {
                        self.toast = None;
                    }
                }
            });
    }
}

impl eframe::App for ViewerApp {
    fn ui(&mut self, ui: &mut egui::Ui, _frame: &mut eframe::Frame) {
        let ctx = ui.ctx().clone();
        let dark_mode = ctx.global_style().visuals.dark_mode;

        self.drain_events(&ctx);
        self.handle_shortcuts_and_drops(&ctx);
        self.show_toolbar(ui);

        // 底部同目录其他 AB 切换栏
        if !self.siblings.is_empty() {
            let out = show_bottom_strip(
                ui,
                &self.siblings,
                self.current_ab_idx,
                &mut self.bottom_cache,
                &mut self.lru_tick,
                &mut self.scroll_bottom_to_current,
                dark_mode,
            );
            let range_key = (self.dir_generation, out.visible_start, out.visible_end);
            if range_key != self.last_scheduled_range {
                self.last_scheduled_range = range_key;
                self.loader.schedule_bottom_range(
                    self.dir_generation,
                    out.visible_start,
                    out.visible_end,
                    out.load_candidates,
                );
            }
            evict_bottom_lru(
                &mut self.bottom_cache,
                out.visible_start,
                out.visible_end,
                self.current_ab_idx,
            );
            if let Some(idx) = out.clicked {
                self.select_sibling(idx, &ctx);
            }
        }

        // 左侧同 AB 多图切换栏（仅在包含多张 Texture2D 时显示）
        if self.textures.len() > 1 {
            if let Some(idx) = show_sidebar_strip(
                ui,
                &self.textures,
                self.selected_tex_idx,
                &self.sidebar_thumbs,
                dark_mode,
            ) {
                self.select_inner_texture(idx);
            }
        }

        self.show_canvas(ui, dark_mode);

        show_properties_window(
            &ctx,
            &mut self.show_properties,
            self.lang,
            self.current_path.as_deref(),
            self.metadata.as_ref(),
            self.textures.get(self.selected_tex_idx),
        );
    }
}

fn sanitize_filename(name: &str) -> String {
    let sanitized: String = name
        .chars()
        .map(|c| match c {
            '/' | '\\' | ':' | '*' | '?' | '"' | '<' | '>' | '|' => '_',
            _ => c,
        })
        .collect();
    if sanitized.is_empty() {
        "texture".to_owned()
    } else {
        sanitized
    }
}

fn parse_input_arg(arg: &str) -> PathBuf {
    if let Some(rest) = arg.strip_prefix("file://") {
        // file:///path/to/file.ab -> percent-decode
        let path_part = rest.strip_prefix("localhost").unwrap_or(rest);
        let decoded = percent_decode(path_part);
        PathBuf::from(decoded)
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

fn main() -> eframe::Result<()> {
    let initial_path = std::env::args().nth(1).map(|a| parse_input_arg(&a));
    let lang = Lang::detect();

    let viewport = egui::ViewportBuilder::default()
        .with_title(lang.app_title())
        .with_inner_size([1100.0, 760.0])
        .with_min_inner_size([520.0, 380.0])
        .with_app_id("AssetBundleViewer");

    let options = eframe::NativeOptions {
        viewport,
        ..Default::default()
    };

    eframe::run_native(
        "AssetBundleViewer",
        options,
        Box::new(move |cc| {
            // 跟随系统亮暗主题
            cc.egui_ctx.set_theme(egui::ThemePreference::System);
            Ok(Box::new(ViewerApp::new(cc, initial_path)))
        }),
    )
}
