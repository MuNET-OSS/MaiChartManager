#[cfg(target_os = "android")]
mod android;
mod i18n;
mod loader;
mod properties;
mod settings;
mod strips;
mod viewer;
#[cfg(target_os = "linux")]
mod wayland_dnd;
#[cfg(target_os = "macos")]
mod macos_open;

use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::time::Instant;

use ab_core::{BundleMetadata, OpenedBundle, TextureDescriptor, encode_png};
use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui::{self, Color32, ColorImage, Key, Rect, TextureOptions, Vec2};

use i18n::Lang;
use loader::{
    BottomEvent, InitialTexture, LoaderHandle, PrimaryEvent, SidebarEvent, scan_sibling_bundles,
};
use properties::show_properties_window;
use settings::AppSettings;
use strips::{
    BottomAction, BottomThumbState, SIDEBAR_SEARCH_THRESHOLD, SidebarAction, SidebarThumbState,
    evict_bottom_lru, evict_sidebar_lru, filter_texture_indices, show_bottom_strip,
    show_sidebar_strip,
};
use viewer::{
    ActiveTexture, ImageTransform, compute_fit_zoom, paint_checkerboard_alpha,
    paint_transformed_texture,
};

const CANVAS_FADE_SECS: f32 = 0.16;
const LOADING_HINT_DELAY_SECS: f32 = 0.18;

struct FadingOutImage {
    texture: ActiveTexture,
    transform: ImageTransform,
    zoom: f32,
    pan: Vec2,
    fade_started_at: Instant,
    start_alpha: f32,
}

enum BgTaskEvent {
    #[cfg(not(target_os = "android"))]
    CopyReady {
        width: u32,
        height: u32,
        rgba: Vec<u8>,
    },
    Toast {
        text: String,
        is_error: bool,
    },
}

struct Toast {
    text: String,
    expires_at: Instant,
    is_error: bool,
}

struct ViewerApp {
    lang: Lang,
    loader: LoaderHandle,
    task_tx: Sender<BgTaskEvent>,
    task_rx: Receiver<BgTaskEvent>,
    #[cfg(not(target_os = "android"))]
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
    fading_out: Option<FadingOutImage>,
    load_started_at: Instant,

    // 视图状态
    zoom: f32,
    pan: Vec2,
    fit_mode: bool,
    transform: ImageTransform,
    last_canvas_size: Vec2,

    // 缩略图缓存与侧边栏搜索状态
    sidebar_thumbs: HashMap<usize, SidebarThumbState>,
    bottom_cache: HashMap<usize, BottomThumbState>,
    lru_tick: u64,
    sidebar_search: String,
    sidebar_filtered_indices: Option<Vec<usize>>,
    sidebar_search_revision: u64,
    reset_sidebar_scroll_top: bool,
    scroll_sidebar_to_current: bool,
    last_scheduled_sidebar_key: (u64, u64, usize, usize),
    scroll_bottom_to_current: bool,
    last_scheduled_range: (u64, usize, usize),

    // UI 浮层与设置
    show_properties: bool,
    theme_pref: egui::ThemePreference,
    show_checkerboard: bool,
    dnd_hovering: bool,
    #[cfg(target_os = "linux")]
    wayland_dnd_rx: Option<Receiver<wayland_dnd::WaylandDndEvent>>,
    #[cfg(target_os = "macos")]
    macos_open_rx: Option<Receiver<PathBuf>>,
    #[cfg(target_os = "android")]
    safe_area: egui::Margin,
    #[cfg(target_os = "android")]
    last_dark_mode: Option<bool>,
    #[cfg(target_os = "android")]
    last_system_is_dark: Option<bool>,
    #[cfg(target_os = "android")]
    mobile_drawer_open: bool,
    #[cfg(target_os = "android")]
    last_back_handled_at: Option<Instant>,
    toast: Option<Toast>,
}

impl ViewerApp {
    fn new(
        cc: &eframe::CreationContext<'_>,
        initial_path: Option<PathBuf>,
        settings: AppSettings,
        #[cfg(target_os = "macos")] macos_open_rx: Option<Receiver<PathBuf>>,
    ) -> Self {
        let loader = LoaderHandle::spawn(cc.egui_ctx.clone());
        let (task_tx, task_rx) = unbounded();
        // 保持 Clipboard 实例随应用存活，防止 Linux X11/Wayland 退出作用域后剪贴板内容丢失
        #[cfg(not(target_os = "android"))]
        let clipboard = arboard::Clipboard::new().ok();
        #[cfg(target_os = "linux")]
        let wayland_dnd_rx = wayland_dnd::try_spawn(cc, cc.egui_ctx.clone());
        #[cfg(target_os = "macos")]
        macos_open::register_egui_context(cc.egui_ctx.clone());

        let mut app = Self {
            lang: Lang::detect(),
            loader,
            task_tx,
            task_rx,
            #[cfg(not(target_os = "android"))]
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
            fading_out: None,
            load_started_at: Instant::now(),
            zoom: 1.0,
            pan: Vec2::ZERO,
            fit_mode: true,
            transform: ImageTransform::default(),
            last_canvas_size: Vec2::ZERO,
            sidebar_thumbs: HashMap::new(),
            bottom_cache: HashMap::new(),
            lru_tick: 0,
            sidebar_search: String::new(),
            sidebar_filtered_indices: None,
            sidebar_search_revision: 0,
            reset_sidebar_scroll_top: false,
            scroll_sidebar_to_current: false,
            last_scheduled_sidebar_key: (u64::MAX, 0, 0, 0),
            scroll_bottom_to_current: false,
            last_scheduled_range: (u64::MAX, 0, 0),
            show_properties: false,
            theme_pref: settings.theme,
            show_checkerboard: settings.show_checkerboard,
            dnd_hovering: false,
            #[cfg(target_os = "linux")]
            wayland_dnd_rx,
            #[cfg(target_os = "macos")]
            macos_open_rx,
            #[cfg(target_os = "android")]
            safe_area: egui::Margin::ZERO,
            #[cfg(target_os = "android")]
            last_dark_mode: None,
            #[cfg(target_os = "android")]
            last_system_is_dark: android::system_is_dark(),
            #[cfg(target_os = "android")]
            mobile_drawer_open: false,
            #[cfg(target_os = "android")]
            last_back_handled_at: None,
            toast: None,
        };

        if let Some(path) = initial_path {
            app.open_path(path, &cc.egui_ctx);
        }
        app
    }

    fn save_settings(&mut self) {
        if let Err(err) = (AppSettings {
            theme: self.theme_pref,
            show_checkerboard: self.show_checkerboard,
        }
        .save())
        {
            self.set_toast(self.lang.err_save_settings(&err.to_string()), true);
        }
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

        self.start_loading_current(path, InitialTexture::First, ctx);
    }

    #[cfg(target_os = "android")]
    fn open_android_files(&mut self, mut paths: Vec<PathBuf>, ctx: &egui::Context) {
        paths.retain(|p| p.is_file());
        if paths.is_empty() {
            return;
        }
        paths.sort_by(|a, b| {
            let an = a.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
            let bn = b.file_name().map(|n| n.to_string_lossy().into_owned()).unwrap_or_default();
            loader::natural_cmp(&an, &bn).then_with(|| a.cmp(b))
        });
        let first = paths[0].clone();
        // 外部 Intent 或 SAF 拷贝到 cacheDir 的文件可能无扩展名，直接作为本次会话列表而不走目录后缀扫描
        self.current_dir = first.parent().map(Path::to_path_buf);
        self.siblings = paths;
        self.current_ab_idx = 0;
        self.dir_generation = self.dir_generation.wrapping_add(1);
        self.bottom_cache.clear();
        self.last_scheduled_range = (u64::MAX, 0, 0);
        self.loader.reset_bottom_dir(self.dir_generation);
        self.scroll_bottom_to_current = true;
        self.mobile_drawer_open = false;
        self.start_loading_current(first, InitialTexture::First, ctx);
    }

    fn select_sibling(&mut self, idx: usize, initial: InitialTexture, ctx: &egui::Context) {
        if idx >= self.siblings.len() || idx == self.current_ab_idx {
            return;
        }
        self.current_ab_idx = idx;
        self.scroll_bottom_to_current = true;
        let path = self.siblings[idx].clone();
        self.start_loading_current(path, initial, ctx);
    }

    fn apply_nav_action(&mut self, action: NavAction, ctx: &egui::Context) {
        match action {
            NavAction::InnerTexture(idx) => self.select_inner_texture(idx, true),
            NavAction::Sibling { index, initial } => self.select_sibling(index, initial, ctx),
        }
    }

    fn navigate_prev(&mut self, ctx: &egui::Context) {
        if let Some(action) = resolve_prev_action(
            self.loading_meta,
            self.selected_tex_idx,
            self.sidebar_filtered_indices.as_deref(),
            self.current_ab_idx,
        ) {
            self.apply_nav_action(action, ctx);
        }
    }

    fn navigate_next(&mut self, ctx: &egui::Context) {
        if let Some(action) = resolve_next_action(
            self.loading_meta,
            self.selected_tex_idx,
            self.textures.len(),
            self.sidebar_filtered_indices.as_deref(),
            self.current_ab_idx,
            self.siblings.len(),
        ) {
            self.apply_nav_action(action, ctx);
        }
    }

    fn rebuild_sidebar_filter(&mut self) {
        if self.textures.len() <= SIDEBAR_SEARCH_THRESHOLD {
            self.sidebar_search.clear();
            self.sidebar_filtered_indices = None;
        } else {
            self.sidebar_filtered_indices =
                filter_texture_indices(&self.textures, &self.sidebar_search);
        }
        self.sidebar_search_revision = self.sidebar_search_revision.wrapping_add(1);
        self.reset_sidebar_scroll_top = true;
    }

    fn clear_sidebar_search(&mut self) {
        self.sidebar_search.clear();
        self.sidebar_filtered_indices = None;
        self.sidebar_search_revision = self.sidebar_search_revision.wrapping_add(1);
        self.reset_sidebar_scroll_top = false;
        self.last_scheduled_sidebar_key = (u64::MAX, 0, 0, 0);
    }

    fn begin_canvas_transition(&mut self) {
        self.load_started_at = Instant::now();
        if let Some(old) = self.active_tex.take() {
            let t = (old.loaded_at.elapsed().as_secs_f32() / CANVAS_FADE_SECS).clamp(0.0, 1.0);
            let cur_alpha = 1.0 - (1.0 - t).powi(3);
            if cur_alpha > 0.01 {
                self.fading_out = Some(FadingOutImage {
                    texture: old,
                    transform: self.transform,
                    zoom: self.zoom,
                    pan: self.pan,
                    fade_started_at: Instant::now(),
                    start_alpha: cur_alpha,
                });
            }
        }
        // 如果 active_tex 已为空（快速连按切换），保留现有 fading_out 避免画面变空白
    }

    fn start_loading_current(
        &mut self,
        path: PathBuf,
        initial: InitialTexture,
        ctx: &egui::Context,
    ) {
        self.begin_canvas_transition();
        self.primary_generation = self.primary_generation.wrapping_add(1);
        self.current_path = Some(path.clone());
        self.loading_meta = true;
        self.load_error = None;
        self.active_tex_error = None;
        self.transform = ImageTransform::default();
        self.fit_mode = true;
        self.pan = Vec2::ZERO;

        let title = match path.file_name() {
            Some(name) => format!("{} — {}", name.to_string_lossy(), self.lang.app_title()),
            None => self.lang.app_title().to_owned(),
        };
        ctx.send_viewport_cmd(egui::ViewportCommand::Title(title));
        let need_bottom_thumb = self.siblings.len() > 1;
        self.loader
            .open_bundle(self.primary_generation, path, initial, need_bottom_thumb);
    }

    fn select_inner_texture(&mut self, idx: usize, scroll_sidebar: bool) {
        if idx >= self.textures.len() || idx == self.selected_tex_idx {
            return;
        }
        self.begin_canvas_transition();
        self.selected_tex_idx = idx;
        if scroll_sidebar {
            self.scroll_sidebar_to_current = true;
        }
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

    #[cfg(not(target_os = "android"))]
    fn set_clipboard_rgba(&mut self, w: u32, h: u32, rgba: Vec<u8>) {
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

    #[cfg(not(target_os = "android"))]
    fn copy_current_image(&mut self) {
        let Some(active) = self.active_tex.as_ref() else {
            return;
        };
        let (w, h, rgba) = self.transform.apply_to_straight_rgba(
            active.decoded.width,
            active.decoded.height,
            &active.decoded.straight_rgba,
        );
        self.set_clipboard_rgba(w, h, rgba);
    }

    #[cfg(not(target_os = "android"))]
    fn copy_texture_from_bundle(&mut self, path: PathBuf, tex_idx: usize, ctx: &egui::Context) {
        // 若恰好是当前已解码贴图，直接复制未变换原图，与右键其他项保持语义一致
        if self.current_path.as_ref() == Some(&path) && self.selected_tex_idx == tex_idx {
            if let Some(active) = self.active_tex.as_ref() {
                let w = active.decoded.width;
                let h = active.decoded.height;
                let rgba = active.decoded.straight_rgba.clone();
                self.set_clipboard_rgba(w, h, rgba);
                return;
            }
        }

        let tx = self.task_tx.clone();
        let ctx = ctx.clone();
        let lang = self.lang;
        std::thread::spawn(move || {
            let res = OpenedBundle::open_path(&path).and_then(|opened| {
                if opened.textures.is_empty() {
                    return Err(ab_core::AbError::InvalidTextureIndex(tex_idx));
                }
                opened.decode_texture(tex_idx)
            });
            match res {
                Ok(decoded) => {
                    let _ = tx.send(BgTaskEvent::CopyReady {
                        width: decoded.width,
                        height: decoded.height,
                        rgba: decoded.straight_rgba,
                    });
                }
                Err(ab_core::AbError::InvalidTextureIndex(_)) => {
                    let _ = tx.send(BgTaskEvent::Toast {
                        text: lang.err_no_texture().to_owned(),
                        is_error: true,
                    });
                }
                Err(err) => {
                    let _ = tx.send(BgTaskEvent::Toast {
                        text: lang.err_copy(&err.to_string()),
                        is_error: true,
                    });
                }
            }
            ctx.request_repaint();
        });
    }

    #[cfg(target_os = "android")]
    fn share_current_image(&mut self, ctx: &egui::Context) {
        let Some(active) = self.active_tex.as_ref() else {
            return;
        };
        let default_name = self
            .textures
            .get(self.selected_tex_idx)
            .map(|t| format!("{}.png", sanitize_filename(&t.name)))
            .unwrap_or_else(|| "texture.png".to_owned());
        let (w, h, rgba) = self.transform.apply_to_straight_rgba(
            active.decoded.width,
            active.decoded.height,
            &active.decoded.straight_rgba,
        );
        let tx = self.task_tx.clone();
        let ctx = ctx.clone();
        let lang = self.lang;
        std::thread::spawn(move || {
            let res = encode_png(w, h, &rgba)
                .map_err(|e| e.to_string())
                .and_then(|bytes| android::share_png(&default_name, &bytes));
            if let Err(err) = res {
                let _ = tx.send(BgTaskEvent::Toast {
                    text: lang.err_share(&err),
                    is_error: true,
                });
                ctx.request_repaint();
            }
        });
    }

    fn export_current_png(&mut self, ctx: &egui::Context) {
        let Some(active) = self.active_tex.as_ref() else {
            return;
        };
        let default_name = self
            .textures
            .get(self.selected_tex_idx)
            .map(|t| format!("{}.png", sanitize_filename(&t.name)))
            .unwrap_or_else(|| "texture.png".to_owned());

        #[cfg(target_os = "android")]
        {
            let (w, h, rgba) = self.transform.apply_to_straight_rgba(
                active.decoded.width,
                active.decoded.height,
                &active.decoded.straight_rgba,
            );
            let tx = self.task_tx.clone();
            let ctx = ctx.clone();
            let lang = self.lang;
            std::thread::spawn(move || {
                let res = encode_png(w, h, &rgba)
                    .map_err(|e| e.to_string())
                    .and_then(|bytes| android::save_png_to_gallery(&default_name, None, &bytes));
                match res {
                    Ok(()) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.saved_to_gallery().to_owned(),
                            is_error: false,
                        });
                    }
                    Err(err) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.err_export(&err),
                            is_error: true,
                        });
                    }
                }
                ctx.request_repaint();
            });
            return;
        }

        #[cfg(not(target_os = "android"))]
        {
            let _ = ctx;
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
            match encode_png(w, h, &rgba)
                .map_err(|e| e.to_string())
                .and_then(|bytes| std::fs::write(&save_path, bytes).map_err(|e| e.to_string()))
            {
                Ok(()) => self.set_toast(self.lang.exported(), false),
                Err(err) => self.set_toast(self.lang.err_export(&err), true),
            }
        }
    }

    fn export_texture_from_bundle(
        &mut self,
        path: PathBuf,
        tex_idx: usize,
        default_stem: String,
        ctx: &egui::Context,
    ) {
        let default_name = format!("{}.png", sanitize_filename(&default_stem));
        #[cfg(target_os = "android")]
        {
            if self.current_path.as_ref() == Some(&path) && self.selected_tex_idx == tex_idx {
                if let Some(active) = self.active_tex.as_ref() {
                    let w = active.decoded.width;
                    let h = active.decoded.height;
                    let rgba = active.decoded.straight_rgba.clone();
                    let tx = self.task_tx.clone();
                    let ctx = ctx.clone();
                    let lang = self.lang;
                    std::thread::spawn(move || {
                        let res = encode_png(w, h, &rgba)
                            .map_err(|e| e.to_string())
                            .and_then(|bytes| {
                                android::save_png_to_gallery(&default_name, None, &bytes)
                            });
                        match res {
                            Ok(()) => {
                                let _ = tx.send(BgTaskEvent::Toast {
                                    text: lang.saved_to_gallery().to_owned(),
                                    is_error: false,
                                });
                            }
                            Err(err) => {
                                let _ = tx.send(BgTaskEvent::Toast {
                                    text: lang.err_export(&err),
                                    is_error: true,
                                });
                            }
                        }
                        ctx.request_repaint();
                    });
                    return;
                }
            }

            let tx = self.task_tx.clone();
            let ctx = ctx.clone();
            let lang = self.lang;
            std::thread::spawn(move || {
                let res = OpenedBundle::open_path(&path)
                    .map_err(|e| e.to_string())
                    .and_then(|opened| {
                        if opened.textures.is_empty() {
                            return Err(lang.err_no_texture().to_owned());
                        }
                        let decoded = opened.decode_texture(tex_idx).map_err(|e| e.to_string())?;
                        let png = encode_png(decoded.width, decoded.height, &decoded.straight_rgba)
                            .map_err(|e| e.to_string())?;
                        android::save_png_to_gallery(&default_name, None, &png)
                    });
                match res {
                    Ok(()) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.saved_to_gallery().to_owned(),
                            is_error: false,
                        });
                    }
                    Err(err) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.err_export(&err),
                            is_error: true,
                        });
                    }
                }
                ctx.request_repaint();
            });
            return;
        }

        #[cfg(not(target_os = "android"))]
        {
            let mut dialog = rfd::FileDialog::new()
                .add_filter(self.lang.png_filter_name(), &["png"])
                .set_file_name(&default_name);
            if let Some(dir) = self.current_dir.as_ref() {
                dialog = dialog.set_directory(dir);
            }
            let Some(save_path) = dialog.save_file() else {
                return;
            };

            // 命中当前已解码贴图时直接编码未变换原图，与右键其他项的文件名与输出语义一致
            if self.current_path.as_ref() == Some(&path) && self.selected_tex_idx == tex_idx {
                if let Some(active) = self.active_tex.as_ref() {
                    match encode_png(
                        active.decoded.width,
                        active.decoded.height,
                        &active.decoded.straight_rgba,
                    )
                    .map_err(|e| e.to_string())
                    .and_then(|bytes| std::fs::write(&save_path, bytes).map_err(|e| e.to_string()))
                    {
                        Ok(()) => self.set_toast(self.lang.exported(), false),
                        Err(err) => self.set_toast(self.lang.err_export(&err), true),
                    }
                    return;
                }
            }

            let tx = self.task_tx.clone();
            let ctx = ctx.clone();
            let lang = self.lang;
            std::thread::spawn(move || {
                let res = OpenedBundle::open_path(&path)
                    .map_err(|e| e.to_string())
                    .and_then(|opened| {
                        if opened.textures.is_empty() {
                            return Err(lang.err_no_texture().to_owned());
                        }
                        let decoded = opened.decode_texture(tex_idx).map_err(|e| e.to_string())?;
                        let png = encode_png(decoded.width, decoded.height, &decoded.straight_rgba)
                            .map_err(|e| e.to_string())?;
                        std::fs::write(&save_path, png).map_err(|e| e.to_string())
                    });
                match res {
                    Ok(()) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.exported().to_owned(),
                            is_error: false,
                        });
                    }
                    Err(err) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.err_export(&err),
                            is_error: true,
                        });
                    }
                }
                ctx.request_repaint();
            });
        }
    }

    fn export_all_textures_from_bundle(&mut self, path: PathBuf, ctx: &egui::Context) {
        #[cfg(target_os = "android")]
        {
            let subfolder = path
                .file_stem()
                .map(|s| sanitize_filename(&s.to_string_lossy()))
                .unwrap_or_else(|| "bundle".to_owned());
            let tx = self.task_tx.clone();
            let ctx = ctx.clone();
            let lang = self.lang;
            std::thread::spawn(move || {
                let res = OpenedBundle::open_path(&path)
                    .map_err(|e| e.to_string())
                    .and_then(|opened| {
                        if opened.textures.is_empty() {
                            return Err(lang.err_no_texture().to_owned());
                        }
                        let mut used_names = HashSet::new();
                        let mut count = 0usize;
                        for (idx, desc) in opened.textures.iter().enumerate() {
                            let base = sanitize_filename(&desc.name);
                            let file_name = unique_png_name(&base, &mut used_names);
                            let decoded = opened.decode_texture(idx).map_err(|e| e.to_string())?;
                            let png =
                                encode_png(decoded.width, decoded.height, &decoded.straight_rgba)
                                    .map_err(|e| e.to_string())?;
                            android::save_png_to_gallery(&file_name, Some(&subfolder), &png)?;
                            count += 1;
                        }
                        Ok(count)
                    });
                match res {
                    Ok(count) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.exported_all(count),
                            is_error: false,
                        });
                    }
                    Err(err) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.err_export(&err),
                            is_error: true,
                        });
                    }
                }
                ctx.request_repaint();
            });
            return;
        }

        #[cfg(not(target_os = "android"))]
        {
            let mut dialog = rfd::FileDialog::new();
            if let Some(dir) = self.current_dir.as_ref() {
                dialog = dialog.set_directory(dir);
            }
            let Some(out_dir) = dialog.pick_folder() else {
                return;
            };

            let tx = self.task_tx.clone();
            let ctx = ctx.clone();
            let lang = self.lang;
            std::thread::spawn(move || {
                let res = OpenedBundle::open_path(&path)
                    .map_err(|e| e.to_string())
                    .and_then(|opened| {
                        if opened.textures.is_empty() {
                            return Err(lang.err_no_texture().to_owned());
                        }
                        let mut used_names = HashSet::new();
                        let mut count = 0usize;
                        for (idx, desc) in opened.textures.iter().enumerate() {
                            let base = sanitize_filename(&desc.name);
                            let file_name = unique_png_name(&base, &mut used_names);
                            let decoded = opened.decode_texture(idx).map_err(|e| e.to_string())?;
                            let png =
                                encode_png(decoded.width, decoded.height, &decoded.straight_rgba)
                                    .map_err(|e| e.to_string())?;
                            std::fs::write(out_dir.join(file_name), png)
                                .map_err(|e| e.to_string())?;
                            count += 1;
                        }
                        Ok(count)
                    });
                match res {
                    Ok(count) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.exported_all(count),
                            is_error: false,
                        });
                    }
                    Err(err) => {
                        let _ = tx.send(BgTaskEvent::Toast {
                            text: lang.err_export(&err),
                            is_error: true,
                        });
                    }
                }
                ctx.request_repaint();
            });
        }
    }

    fn open_file_dialog(&mut self, ctx: &egui::Context) {
        #[cfg(target_os = "android")]
        {
            let _ = ctx;
            if let Err(err) = android::launch_file_picker() {
                self.set_toast(self.lang.err_open(&err), true);
            }
            return;
        }
        #[cfg(not(target_os = "android"))]
        {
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
    }

    fn drain_events(&mut self, ctx: &egui::Context) {
        while let Ok(ev) = self.loader.primary_rx.try_recv() {
            match ev {
                PrimaryEvent::MetaLoaded {
                    generation,
                    metadata,
                    textures,
                    initial_index,
                } => {
                    if generation != self.primary_generation {
                        continue;
                    }
                    self.loading_meta = false;
                    self.load_error = None;
                    let is_empty = textures.is_empty();
                    self.metadata = Some(metadata);
                    self.textures = textures;
                    self.selected_tex_idx = initial_index;
                    self.sidebar_thumbs.clear();
                    self.clear_sidebar_search();
                    self.scroll_sidebar_to_current = true;
                    if is_empty
                        && self.siblings.len() > 1
                        && !matches!(
                            self.bottom_cache.get(&self.current_ab_idx),
                            Some(BottomThumbState::Loaded { .. })
                        )
                    {
                        self.lru_tick = self.lru_tick.wrapping_add(1);
                        self.bottom_cache.insert(
                            self.current_ab_idx,
                            BottomThumbState::Loaded {
                                texture_count: 0,
                                is_alpha8: false,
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
                    let is_alpha8 = self
                        .textures
                        .get(index)
                        .is_some_and(TextureDescriptor::is_alpha8);
                    self.active_tex = Some(ActiveTexture::new(decoded, is_alpha8));
                    self.active_tex_error = None;
                    if self.fit_mode {
                        self.update_fit_zoom();
                    }
                }
                PrimaryEvent::CurrentBottomThumb {
                    generation,
                    texture_count,
                    is_alpha8,
                    image,
                } => {
                    if generation != self.primary_generation || self.siblings.len() <= 1 {
                        continue;
                    }
                    // 允许用成功的主图缩略图恢复此前失败的缓存条目，但不再重复覆盖已有成功项
                    if matches!(
                        self.bottom_cache.get(&self.current_ab_idx),
                        Some(BottomThumbState::Loaded { .. })
                    ) {
                        continue;
                    }
                    let color_img = ColorImage::from_rgba_premultiplied(
                        [image.width as usize, image.height as usize],
                        &image.rgba,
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
                            texture_count,
                            is_alpha8,
                            texture: Some(tex),
                            loaded_at: Instant::now(),
                            last_used: self.lru_tick,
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
                    self.metadata = None;
                    self.textures.clear();
                    self.selected_tex_idx = 0;
                    self.sidebar_thumbs.clear();
                    self.clear_sidebar_search();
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

        while let Ok(ev) = self.loader.sidebar_rx.try_recv() {
            match ev {
                SidebarEvent::Loaded {
                    generation,
                    index,
                    image,
                } => {
                    if generation != self.primary_generation {
                        continue;
                    }
                    self.lru_tick = self.lru_tick.wrapping_add(1);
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
                        SidebarThumbState::Loaded {
                            texture: tex,
                            loaded_at: Instant::now(),
                            last_used: self.lru_tick,
                        },
                    );
                }
                SidebarEvent::Failed { generation, index } => {
                    if generation != self.primary_generation
                        || matches!(
                            self.sidebar_thumbs.get(&index),
                            Some(SidebarThumbState::Loaded { .. })
                        )
                    {
                        continue;
                    }
                    self.lru_tick = self.lru_tick.wrapping_add(1);
                    self.sidebar_thumbs.insert(
                        index,
                        SidebarThumbState::Failed {
                            last_used: self.lru_tick,
                        },
                    );
                }
            }
        }

        while let Ok(ev) = self.loader.bottom_rx.try_recv() {
            match ev {
                BottomEvent::Loaded {
                    dir_generation,
                    index,
                    texture_count,
                    is_alpha8,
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
                            is_alpha8,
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
                    if dir_generation != self.dir_generation
                        || matches!(
                            self.bottom_cache.get(&index),
                            Some(BottomThumbState::Loaded { .. })
                        )
                    {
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

        while let Ok(ev) = self.task_rx.try_recv() {
            match ev {
                #[cfg(not(target_os = "android"))]
                BgTaskEvent::CopyReady {
                    width,
                    height,
                    rgba,
                } => {
                    self.set_clipboard_rgba(width, height, rgba);
                }
                BgTaskEvent::Toast { text, is_error } => {
                    self.set_toast(text, is_error);
                }
            }
        }

        #[cfg(target_os = "android")]
        for ev in android::drain_events() {
            match ev {
                android::AndroidEvent::OpenFiles(paths) => {
                    self.open_android_files(paths, ctx);
                }
                android::AndroidEvent::Error(err) => {
                    self.set_toast(self.lang.err_open(&err), true);
                }
                android::AndroidEvent::BackPressed => {
                    self.handle_android_back(ctx);
                }
            }
        }

        #[cfg(target_os = "linux")]
        {
            let mut dropped_paths = Vec::new();
            if let Some(rx) = self.wayland_dnd_rx.as_ref() {
                while let Ok(ev) = rx.try_recv() {
                    match ev {
                        wayland_dnd::WaylandDndEvent::HoverChanged(v) => {
                            self.dnd_hovering = v;
                        }
                        wayland_dnd::WaylandDndEvent::Dropped(path) => {
                            dropped_paths.push(path);
                        }
                    }
                }
            }
            if let Some(path) = dropped_paths.into_iter().find(|p| p.is_file()) {
                self.open_path(path, ctx);
            }
        }

        #[cfg(target_os = "macos")]
        {
            let mut opened_path = None;
            if let Some(rx) = self.macos_open_rx.as_ref() {
                while let Ok(path) = rx.try_recv() {
                    if opened_path.is_none() && path.is_file() {
                        opened_path = Some(path);
                    }
                }
            }
            if let Some(path) = opened_path {
                self.open_path(path, ctx);
                ctx.send_viewport_cmd(egui::ViewportCommand::Minimized(false));
                ctx.send_viewport_cmd(egui::ViewportCommand::Focus);
            }
        }
    }

    #[cfg(target_os = "android")]
    fn handle_android_back(&mut self, ctx: &egui::Context) {
        // 防抖：避免极少数 ROM 同时派发 OnBackInvokedCallback 与 AKEYCODE_BACK 造成连退两级
        if self
            .last_back_handled_at
            .is_some_and(|t| t.elapsed() < std::time::Duration::from_millis(80))
        {
            return;
        }
        self.last_back_handled_at = Some(Instant::now());

        if egui::Popup::is_any_open(ctx) {
            egui::Popup::close_all(ctx);
        } else if ctx.egui_wants_keyboard_input() {
            ctx.memory_mut(|m| {
                if let Some(id) = m.focused() {
                    m.surrender_focus(id);
                }
            });
        } else if self.show_properties {
            self.show_properties = false;
        } else if self.mobile_drawer_open {
            self.mobile_drawer_open = false;
        } else {
            android::exit_or_move_to_back();
        }
    }

    fn handle_shortcuts_and_drops(&mut self, ctx: &egui::Context) {
        // 拖拽文件打开（Windows / X11 原生 winit 事件）
        let dropped = ctx.input(|i| i.raw.dropped_files.clone());
        if let Some(first) = dropped.into_iter().next() {
            let path = first.path();
            if path.is_file() {
                self.open_path(path.to_path_buf(), ctx);
            }
        }

        // 在输入框焦点判断前消费返回键，确保搜索框聚焦时按返回也能先收起焦点
        #[cfg(target_os = "android")]
        if ctx.input(|i| i.key_pressed(Key::BrowserBack)) {
            self.handle_android_back(ctx);
            return;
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
            // egui-winit 会将 Ctrl+C 转成 Event::Copy 而非 Key::C，需同时检测两者
            let copy_event = i.events.iter().any(|e| matches!(e, egui::Event::Copy));
            (
                cmd && i.key_pressed(Key::O),
                copy_event || (cmd && i.key_pressed(Key::C)),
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
        #[cfg(not(target_os = "android"))]
        if copy_pressed {
            self.copy_current_image();
        }
        #[cfg(target_os = "android")]
        let _ = copy_pressed;
        if save_pressed {
            self.export_current_png(ctx);
        }
        if left {
            self.navigate_prev(ctx);
        }
        if right {
            self.navigate_next(ctx);
        }
        if up && !self.loading_meta {
            let target = match self.sidebar_filtered_indices.as_deref() {
                Some(list) if !list.is_empty() => {
                    match list.iter().position(|&i| i == self.selected_tex_idx) {
                        Some(pos) if pos > 0 => Some(list[pos - 1]),
                        None => list.last().copied(),
                        Some(_) => None,
                    }
                }
                Some(_) => None,
                None => (self.selected_tex_idx > 0).then_some(self.selected_tex_idx - 1),
            };
            if let Some(idx) = target {
                self.select_inner_texture(idx, true);
            }
        }
        if down && !self.loading_meta {
            let target = match self.sidebar_filtered_indices.as_deref() {
                Some(list) if !list.is_empty() => {
                    match list.iter().position(|&i| i == self.selected_tex_idx) {
                        Some(pos) if pos + 1 < list.len() => Some(list[pos + 1]),
                        None => list.first().copied(),
                        Some(_) => None,
                    }
                }
                Some(_) => None,
                None => (self.selected_tex_idx + 1 < self.textures.len())
                    .then_some(self.selected_tex_idx + 1),
            };
            if let Some(idx) = target {
                self.select_inner_texture(idx, true);
            }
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

    fn floating_panel_frame(dark_mode: bool, padding: egui::Margin) -> egui::Frame {
        let (fill, stroke_col) = if dark_mode {
            (
                Color32::from_rgba_unmultiplied(28, 28, 32, 185),
                Color32::from_rgba_unmultiplied(255, 255, 255, 36),
            )
        } else {
            (
                Color32::from_rgba_unmultiplied(248, 248, 250, 195),
                Color32::from_rgba_unmultiplied(0, 0, 0, 28),
            )
        };
        egui::Frame::NONE
            .fill(fill)
            .stroke(egui::Stroke::new(1.0, stroke_col))
            .corner_radius(egui::CornerRadius::same(12))
            .inner_margin(padding)
    }

    fn floating_icon_button(
        ui: &mut egui::Ui,
        icon: VecIcon,
        tooltip: &str,
        enabled: bool,
        min_w: f32,
    ) -> bool {
        let btn = egui::Button::new("")
            .min_size(Vec2::new(min_w, 34.0))
            .corner_radius(egui::CornerRadius::same(8))
            .fill(Color32::TRANSPARENT);
        let resp = ui.add_enabled(enabled, btn).on_hover_text(tooltip);
        let color = if enabled {
            ui.style().interact(&resp).fg_stroke.color
        } else {
            ui.visuals()
                .widgets
                .noninteractive
                .fg_stroke
                .color
                .linear_multiply(0.45)
        };
        paint_vec_icon(ui.painter(), resp.rect.center(), icon, color);
        resp.clicked()
    }

    /// 用矢量折线绘制左右尖括号，避免 Windows 回退到 Emoji 字体变成带框图标
    fn floating_chevron_button(
        ui: &mut egui::Ui,
        right: bool,
        tooltip: &str,
        enabled: bool,
        min_w: f32,
    ) -> bool {
        let btn = egui::Button::new("")
            .min_size(Vec2::new(min_w, 34.0))
            .corner_radius(egui::CornerRadius::same(8))
            .fill(Color32::TRANSPARENT);
        let resp = ui.add_enabled(enabled, btn).on_hover_text(tooltip);
        let color = if enabled {
            ui.style().interact(&resp).fg_stroke.color
        } else {
            ui.visuals()
                .widgets
                .noninteractive
                .fg_stroke
                .color
                .linear_multiply(0.45)
        };
        let c = resp.rect.center();
        let dx = 3.0;
        let dy = 5.5;
        let points = if right {
            vec![
                egui::pos2(c.x - dx, c.y - dy),
                egui::pos2(c.x + dx, c.y),
                egui::pos2(c.x - dx, c.y + dy),
            ]
        } else {
            vec![
                egui::pos2(c.x + dx, c.y - dy),
                egui::pos2(c.x - dx, c.y),
                egui::pos2(c.x + dx, c.y + dy),
            ]
        };
        ui.painter()
            .add(egui::Shape::line(points, egui::Stroke::new(2.0, color)));
        resp.clicked()
    }

    fn show_floating_controls(&mut self, ctx: &egui::Context, canvas_rect: Rect, dark_mode: bool) {
        if self.current_path.is_none() && self.siblings.len() <= 1 {
            return;
        }

        let compact = canvas_rect.width() < 520.0;
        let btn_w = if compact { 30.0 } else { 36.0 };
        let bottom_inset = {
            #[cfg(target_os = "android")]
            {
                if self.siblings.len() > 1 {
                    0.0
                } else {
                    self.safe_area.bottom as f32
                }
            }
            #[cfg(not(target_os = "android"))]
            {
                0.0
            }
        };

        let has_image = self.active_tex.is_some();
        let frame = Self::floating_panel_frame(
            dark_mode,
            egui::Margin::symmetric(if compact { 6 } else { 10 }, 6),
        );
        egui::Area::new(egui::Id::unique("ab_floating_controls"))
            // 置于 Background 层：高于 CentralPanel（画布垫底），但永远低于 Middle 层的属性窗口
            .order(egui::Order::Background)
            .fixed_pos(egui::pos2(
                canvas_rect.center().x,
                canvas_rect.bottom() - 14.0 - bottom_inset,
            ))
            .pivot(egui::Align2::CENTER_BOTTOM)
            .show(ctx, |ui| {
                ui.style_mut().wrap_mode = Some(egui::TextWrapMode::Extend);
                frame.show(ui, |ui| {
                    ui.horizontal(|ui| {
                        ui.spacing_mut().item_spacing.x = if compact { 2.0 } else { 4.0 };

                        let show_nav = self.siblings.len() > 1 || self.textures.len() > 1;
                        if show_nav {
                            let prev_action = resolve_prev_action(
                                self.loading_meta,
                                self.selected_tex_idx,
                                self.sidebar_filtered_indices.as_deref(),
                                self.current_ab_idx,
                            );
                            let next_action = resolve_next_action(
                                self.loading_meta,
                                self.selected_tex_idx,
                                self.textures.len(),
                                self.sidebar_filtered_indices.as_deref(),
                                self.current_ab_idx,
                                self.siblings.len(),
                            );
                            let prev_tip = if matches!(prev_action, Some(NavAction::InnerTexture(_)))
                                || (prev_action.is_none() && self.textures.len() > 1)
                            {
                                self.lang.prev_image()
                            } else {
                                self.lang.prev_ab()
                            };
                            let next_tip = if matches!(next_action, Some(NavAction::InnerTexture(_)))
                                || (next_action.is_none() && self.textures.len() > 1)
                            {
                                self.lang.next_image()
                            } else {
                                self.lang.next_ab()
                            };

                            if Self::floating_chevron_button(
                                ui,
                                false,
                                prev_tip,
                                prev_action.is_some(),
                                btn_w,
                            ) {
                                if let Some(act) = prev_action {
                                    self.apply_nav_action(act, ctx);
                                }
                            }
                            let (counter_text, width_basis) = if self.textures.len() > 1 {
                                if let Some(list) = self.sidebar_filtered_indices.as_deref() {
                                    if list.is_empty() {
                                        ("0 / 0".to_owned(), 1)
                                    } else if let Some(pos) =
                                        list.iter().position(|&i| i == self.selected_tex_idx)
                                    {
                                        (format!("{} / {}", pos + 1, list.len()), list.len())
                                    } else {
                                        (format!("— / {}", list.len()), list.len())
                                    }
                                } else {
                                    (
                                        format!(
                                            "{} / {}",
                                            self.selected_tex_idx + 1,
                                            self.textures.len()
                                        ),
                                        self.textures.len(),
                                    )
                                }
                            } else {
                                (
                                    format!(
                                        "{} / {}",
                                        self.current_ab_idx + 1,
                                        self.siblings.len()
                                    ),
                                    self.siblings.len(),
                                )
                            };
                            let max_digits = width_basis.to_string().len();
                            let counter_w = (max_digits * 2 + 3) as f32 * 7.8 + 8.0;
                            ui.add_sized(
                                [counter_w, 34.0],
                                egui::Label::new(egui::RichText::new(counter_text).size(13.0))
                                    .extend(),
                            );
                            if Self::floating_chevron_button(
                                ui,
                                true,
                                next_tip,
                                next_action.is_some(),
                                btn_w,
                            ) {
                                if let Some(act) = next_action {
                                    self.apply_nav_action(act, ctx);
                                }
                            }
                            ui.separator();
                        }

                        // 切换文件瞬间保持旋转/缩放按钮占位不卸载，避免整条控制栏宽度闪动
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::RotateCcw,
                            self.lang.rotate_ccw(),
                            has_image,
                            btn_w,
                        ) {
                            self.transform.rotate_ccw();
                            if self.fit_mode {
                                self.update_fit_zoom();
                            }
                        }
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::RotateCw,
                            self.lang.rotate_cw(),
                            has_image,
                            btn_w,
                        ) {
                            self.transform.rotate_cw();
                            if self.fit_mode {
                                self.update_fit_zoom();
                            }
                        }
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::FlipH,
                            self.lang.flip_h(),
                            has_image,
                            btn_w,
                        ) {
                            self.transform.toggle_flip_h();
                        }
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::FlipV,
                            self.lang.flip_v(),
                            has_image,
                            btn_w,
                        ) {
                            self.transform.toggle_flip_v();
                        }

                        ui.separator();
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::ZoomOut,
                            self.lang.zoom_out(),
                            has_image,
                            btn_w,
                        ) {
                            self.zoom_by_factor(0.8, Vec2::ZERO);
                        }
                        let pct_text = if has_image {
                            format!("{:.0}%", self.zoom * 100.0)
                        } else {
                            "—".to_owned()
                        };
                        let pct_btn = egui::Button::new(egui::RichText::new(pct_text).size(13.0))
                            .min_size(Vec2::new(if compact { 46.0 } else { 54.0 }, 34.0))
                            .corner_radius(egui::CornerRadius::same(8))
                            .fill(Color32::TRANSPARENT);
                        let pct_tip = if self.fit_mode {
                            self.lang.actual_size()
                        } else {
                            self.lang.fit_window()
                        };
                        if ui
                            .add_enabled(has_image, pct_btn)
                            .on_hover_text(pct_tip)
                            .clicked()
                        {
                            if self.fit_mode {
                                self.fit_mode = false;
                                self.zoom = 1.0;
                                self.pan = Vec2::ZERO;
                            } else {
                                self.fit_mode = true;
                                self.update_fit_zoom();
                            }
                        }
                        if Self::floating_icon_button(
                            ui,
                            VecIcon::ZoomIn,
                            self.lang.zoom_in(),
                            has_image,
                            btn_w,
                        ) {
                            self.zoom_by_factor(1.25, Vec2::ZERO);
                        }
                        // 窄屏下隐藏单独的「适应窗口」文字按钮，避免控制栏超出手机竖屏宽度（百分比按钮已支持切换）
                        if !compact {
                            let fit_btn = egui::Button::new(
                                egui::RichText::new(self.lang.fit_window()).size(13.0),
                            )
                            .min_size(Vec2::new(0.0, 34.0))
                            .corner_radius(egui::CornerRadius::same(8))
                            .fill(Color32::TRANSPARENT);
                            if ui.add_enabled(has_image, fit_btn).clicked() {
                                self.fit_mode = true;
                                self.update_fit_zoom();
                            }
                        }
                    });
                });
            });
    }

    #[cfg(target_os = "android")]
    fn show_mobile_top_bar(
        &mut self,
        root_ui: &mut egui::Ui,
        ctx: &egui::Context,
        is_narrow: bool,
    ) -> f32 {
        let bar_fill = ctx.global_style().visuals.panel_fill;
        let stroke = ctx.global_style().visuals.widgets.noninteractive.bg_stroke;
        let margin = egui::Margin {
            top: self.safe_area.top.saturating_add(6),
            bottom: 6,
            left: self.safe_area.left.saturating_add(8),
            right: self.safe_area.right.saturating_add(8),
        };
        let frame = egui::Frame::NONE.fill(bar_fill).inner_margin(margin);

        let panel_resp = egui::Panel::top("ab_mobile_top_bar")
            .frame(frame)
            .resizable(false)
            .show(root_ui, |ui| {
                ui.horizontal(|ui| {
                    ui.spacing_mut().item_spacing.x = 6.0;

                    if self.textures.len() > 1 && is_narrow {
                        let count_text = self.textures.len().to_string();
                        let font_id = egui::FontId::proportional(13.5);
                        let text_color_preview = ui.visuals().text_color();
                        let galley = ui.painter().layout_no_wrap(
                            count_text,
                            font_id,
                            text_color_preview,
                        );
                        let icon_w = 14.0;
                        let gap = 6.0;
                        let pad_x = 10.0;
                        let btn_w = pad_x * 2.0 + icon_w + gap + galley.size().x;
                        let btn = egui::Button::new("")
                            .selected(self.mobile_drawer_open)
                            .min_size(Vec2::new(btn_w, 32.0));
                        let resp = ui.add(btn).on_hover_text(self.lang.texture_list());
                        let fg = ui.style().interact(&resp).fg_stroke.color;
                        // 矢量绘制三条横线替代 ☰，避免 Android 字体缺字显示成豆腐块
                        let icon_left = resp.rect.left() + pad_x;
                        let icon_right = icon_left + icon_w;
                        let cy = resp.rect.center().y;
                        let bar_stroke = egui::Stroke::new(1.8, fg);
                        for dy in [-4.5_f32, 0.0, 4.5] {
                            ui.painter().hline(icon_left..=icon_right, cy + dy, bar_stroke);
                        }
                        ui.painter().galley(
                            egui::pos2(icon_right + gap, cy - galley.size().y * 0.5),
                            galley,
                            fg,
                        );
                        if resp.clicked() {
                            self.mobile_drawer_open = !self.mobile_drawer_open;
                        }
                    }

                    let title = self
                        .current_path
                        .as_ref()
                        .and_then(|p| p.file_name())
                        .map(|n| n.to_string_lossy().into_owned())
                        .unwrap_or_else(|| self.lang.app_title().to_owned());

                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let more_resp = ui
                            .add(egui::Button::new("").min_size(Vec2::new(34.0, 32.0)))
                            .on_hover_text(self.lang.more_actions());
                        let dots_color = ui.style().interact(&more_resp).fg_stroke.color;
                        let dc = more_resp.rect.center();
                        // 矢量绘制三个圆点替代 ⋯，避免不同 ROM 符号字体缺失或偏位
                        for dx in [-5.0_f32, 0.0, 5.0] {
                            ui.painter()
                                .circle_filled(egui::pos2(dc.x + dx, dc.y), 1.8, dots_color);
                        }
                        egui::Popup::menu(&more_resp).show(|ui| {
                            style_context_menu(ui);
                            if self.current_path.is_some() {
                                let has_image = self.active_tex.is_some();
                                if ui
                                    .add_enabled(
                                        has_image,
                                        egui::Button::new(self.lang.share_image()),
                                    )
                                    .clicked()
                                {
                                    self.share_current_image(ctx);
                                    ui.close();
                                }
                                if ui
                                    .add_enabled(
                                        has_image,
                                        egui::Button::new(self.lang.export_png()),
                                    )
                                    .clicked()
                                {
                                    self.export_current_png(ctx);
                                    ui.close();
                                }
                                if self.textures.len() > 1
                                    && ui.button(self.lang.export_all_png()).clicked()
                                {
                                    if let Some(path) = self.current_path.clone() {
                                        self.export_all_textures_from_bundle(path, ctx);
                                    }
                                    ui.close();
                                }
                                if self.metadata.is_some() {
                                    ui.separator();
                                    if ui.button(self.lang.properties_ellipsis()).clicked() {
                                        self.show_properties = true;
                                        ui.close();
                                    }
                                }
                                ui.separator();
                            }

                            let mut changed = false;
                            changed |= ui
                                .radio_value(
                                    &mut self.theme_pref,
                                    egui::ThemePreference::System,
                                    self.lang.theme_system(),
                                )
                                .changed();
                            changed |= ui
                                .radio_value(
                                    &mut self.theme_pref,
                                    egui::ThemePreference::Light,
                                    self.lang.theme_light(),
                                )
                                .changed();
                            changed |= ui
                                .radio_value(
                                    &mut self.theme_pref,
                                    egui::ThemePreference::Dark,
                                    self.lang.theme_dark(),
                                )
                                .changed();
                            if changed {
                                apply_theme_preference(ctx, self.theme_pref);
                                self.save_settings();
                            }
                            ui.separator();
                            if ui
                                .checkbox(&mut self.show_checkerboard, self.lang.checkerboard_bg())
                                .changed()
                            {
                                self.save_settings();
                            }
                        });

                        if ui
                            .add(
                                egui::Button::new(self.lang.open_short())
                                    .min_size(Vec2::new(0.0, 32.0)),
                            )
                            .clicked()
                        {
                            self.open_file_dialog(ctx);
                        }

                        ui.with_layout(egui::Layout::left_to_right(egui::Align::Center), |ui| {
                            ui.add(
                                egui::Label::new(egui::RichText::new(title).strong().size(14.5))
                                    .truncate(),
                            );
                        });
                    });
                });
            });

        // 顶栏仅保留底部一条分割线，避免上/左/右出现多余边框
        let rect = panel_resp.response.rect;
        root_ui
            .painter()
            .hline(rect.x_range(), rect.bottom(), stroke);
        rect.bottom()
    }

    fn show_tex_info_badge(&self, ctx: &egui::Context, canvas_rect: Rect, dark_mode: bool) {
        let Some(desc) = self.textures.get(self.selected_tex_idx) else {
            return;
        };
        let frame = Self::floating_panel_frame(dark_mode, egui::Margin::symmetric(10, 6));
        let (pos, pivot) = if canvas_rect.width() < 560.0 {
            (
                egui::pos2(canvas_rect.right() - 10.0, canvas_rect.top() + 10.0),
                egui::Align2::RIGHT_TOP,
            )
        } else {
            (
                egui::pos2(canvas_rect.right() - 14.0, canvas_rect.bottom() - 14.0),
                egui::Align2::RIGHT_BOTTOM,
            )
        };
        egui::Area::new(egui::Id::unique("ab_tex_info_badge"))
            // 置于 Background 层，避免盖住 Middle 层的属性窗口
            .order(egui::Order::Background)
            .interactable(false)
            .fixed_pos(pos)
            .pivot(pivot)
            .show(ctx, |ui| {
                ui.style_mut().wrap_mode = Some(egui::TextWrapMode::Extend);
                frame.show(ui, |ui| {
                    ui.add(
                        egui::Label::new(
                            egui::RichText::new(format!(
                                "{}×{} {}",
                                desc.width, desc.height, desc.format_name
                            ))
                            .size(12.5),
                        )
                        .extend(),
                    );
                });
            });
    }

    fn show_canvas(&mut self, root_ui: &mut egui::Ui, dark_mode: bool) -> Rect {
        let ctx = root_ui.ctx().clone();
        let mut canvas_rect = Rect::NOTHING;
        egui::CentralPanel::default()
            .frame(egui::Frame::NONE.fill(ctx.global_style().visuals.panel_fill))
            .show(root_ui, |ui| {
                let rect = ui.available_rect_before_wrap();
                canvas_rect = rect;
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

                // 双指捏合缩放与平移（优先于单指拖拽，避免两种手势叠加偏移）
                let multi_touch = ctx.input(|i| i.multi_touch());
                if let Some(mt) = multi_touch {
                    if self.active_tex.is_some() {
                        if (mt.zoom_delta - 1.0).abs() > 0.0005 {
                            let anchor = mt.center_pos - rect.center();
                            self.zoom_by_factor(mt.zoom_delta, anchor);
                        }
                        if mt.translation_delta.length_sq() > 0.0 {
                            self.pan += mt.translation_delta;
                            self.fit_mode = false;
                        }
                    }
                } else if response.dragged_by(egui::PointerButton::Primary)
                    && self.active_tex.is_some()
                {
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

                // 绘制旧图淡出层，使切换期间不会出现空白闪烁
                let painter = ui.painter().with_clip_rect(rect);
                let ppp = ctx.pixels_per_point();
                if let Some(fading) = self.fading_out.as_mut() {
                    let t = (fading.fade_started_at.elapsed().as_secs_f32() / CANVAS_FADE_SECS)
                        .clamp(0.0, 1.0);
                    let out_alpha = fading.start_alpha * (1.0 - t).powi(2);
                    if out_alpha > 0.005 {
                        ctx.request_repaint();
                        let (ow, oh) = fading
                            .transform
                            .oriented_size(fading.texture.decoded.width, fading.texture.decoded.height);
                        let display_size = Vec2::new(ow as f32 * fading.zoom, oh as f32 * fading.zoom);
                        let img_rect = Rect::from_center_size(rect.center() + fading.pan, display_size);
                        let alpha_u8 = (out_alpha * 255.0).round() as u8;
                        if fading.texture.is_alpha8 {
                            painter.rect_filled(
                                img_rect,
                                0.0,
                                Color32::from_rgba_unmultiplied(0, 0, 0, alpha_u8),
                            );
                        } else if self.show_checkerboard {
                            paint_checkerboard_alpha(&painter, img_rect, dark_mode, 12.0, out_alpha);
                        }
                        let tex_handle = fading.texture.texture_for_display(
                            &ctx,
                            display_size.x * ppp,
                            display_size.y * ppp,
                            fading.zoom,
                        );
                        paint_transformed_texture(
                            &painter,
                            img_rect,
                            tex_handle,
                            fading.transform,
                            Color32::from_white_alpha(alpha_u8),
                        );
                    } else {
                        self.fading_out = None;
                    }
                }

                // 绘制当前内容
                if self.current_path.is_none() {
                    painter.text(
                        rect.center() - Vec2::new(0.0, 18.0),
                        egui::Align2::CENTER_CENTER,
                        self.lang.no_file_hint(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                    let open_rect = Rect::from_center_size(
                        rect.center() + Vec2::new(0.0, 20.0),
                        Vec2::new(140.0, 32.0),
                    );
                    if ui
                        .put(open_rect, egui::Button::new(self.lang.open_file_ellipsis()))
                        .clicked()
                    {
                        self.open_file_dialog(&ctx);
                    }
                } else if let Some(err) = self.load_error.as_deref() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        err,
                        egui::FontId::proportional(14.0),
                        ui.visuals().error_fg_color,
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
                    let t = (active.loaded_at.elapsed().as_secs_f32() / CANVAS_FADE_SECS)
                        .clamp(0.0, 1.0);
                    let in_alpha = 1.0 - (1.0 - t).powi(3);
                    if t < 1.0 {
                        ctx.request_repaint();
                    }
                    let (ow, oh) = self
                        .transform
                        .oriented_size(active.decoded.width, active.decoded.height);
                    let display_size = Vec2::new(ow as f32 * self.zoom, oh as f32 * self.zoom);
                    let img_rect = Rect::from_center_size(rect.center() + self.pan, display_size);

                    let alpha_u8 = (in_alpha * 255.0).round() as u8;
                    if active.is_alpha8 {
                        painter.rect_filled(
                            img_rect,
                            0.0,
                            Color32::from_rgba_unmultiplied(0, 0, 0, alpha_u8),
                        );
                    } else if self.show_checkerboard {
                        paint_checkerboard_alpha(&painter, img_rect, dark_mode, 12.0, in_alpha);
                    }

                    let phys_w = display_size.x * ppp;
                    let phys_h = display_size.y * ppp;
                    let tex_handle =
                        active.texture_for_display(&ctx, phys_w, phys_h, self.zoom);
                    paint_transformed_texture(
                        &painter,
                        img_rect,
                        tex_handle,
                        self.transform,
                        Color32::from_white_alpha(alpha_u8),
                    );
                } else if !self.loading_meta && self.textures.is_empty() {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.no_texture_hint(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                } else if self.load_started_at.elapsed().as_secs_f32() >= LOADING_HINT_DELAY_SECS {
                    painter.text(
                        rect.center(),
                        egui::Align2::CENTER_CENTER,
                        self.lang.loading(),
                        egui::FontId::proportional(14.0),
                        ui.visuals().weak_text_color(),
                    );
                } else {
                    ctx.request_repaint_after(std::time::Duration::from_millis(30));
                }

                // 右键菜单
                response.context_menu(|ui| {
                    style_context_menu(ui);
                    if self.current_path.is_some() {
                        let has_image = self.active_tex.is_some();
                        #[cfg(not(target_os = "android"))]
                        if ui
                            .add_enabled(has_image, egui::Button::new(self.lang.copy_image()))
                            .clicked()
                        {
                            self.copy_current_image();
                            ui.close();
                        }
                        #[cfg(target_os = "android")]
                        if ui
                            .add_enabled(has_image, egui::Button::new(self.lang.share_image()))
                            .clicked()
                        {
                            self.share_current_image(&ctx);
                            ui.close();
                        }
                        if ui
                            .add_enabled(has_image, egui::Button::new(self.lang.export_png()))
                            .clicked()
                        {
                            self.export_current_png(&ctx);
                            ui.close();
                        }
                        if self.textures.len() > 1 {
                            if ui.button(self.lang.export_all_png()).clicked() {
                                if let Some(path) = self.current_path.clone() {
                                    self.export_all_textures_from_bundle(path, &ctx);
                                }
                                ui.close();
                            }
                        }
                        ui.separator();
                    }

                    if ui.button(self.lang.open_file_ellipsis()).clicked() {
                        self.open_file_dialog(&ctx);
                        ui.close();
                    }

                    ui.separator();
                    ui.menu_button(self.lang.settings(), |ui| {
                        style_context_menu(ui);
                        let mut changed = false;
                        changed |= ui
                            .radio_value(
                                &mut self.theme_pref,
                                egui::ThemePreference::System,
                                self.lang.theme_system(),
                            )
                            .changed();
                        changed |= ui
                            .radio_value(
                                &mut self.theme_pref,
                                egui::ThemePreference::Light,
                                self.lang.theme_light(),
                            )
                            .changed();
                        changed |= ui
                            .radio_value(
                                &mut self.theme_pref,
                                egui::ThemePreference::Dark,
                                self.lang.theme_dark(),
                            )
                            .changed();
                        if changed {
                            apply_theme_preference(&ctx, self.theme_pref);
                            self.save_settings();
                        }
                        ui.separator();
                        if ui
                            .checkbox(&mut self.show_checkerboard, self.lang.checkerboard_bg())
                            .changed()
                        {
                            self.save_settings();
                        }
                    });

                    if self.metadata.is_some() {
                        ui.separator();
                        if ui.button(self.lang.properties_ellipsis()).clicked() {
                            self.show_properties = true;
                            ui.close();
                        }
                    }
                });

                // 拖拽悬停视觉反馈
                let hovering_file =
                    self.dnd_hovering || ctx.input(|i| !i.raw.hovered_files.is_empty());
                if hovering_file {
                    let accent = ui.visuals().selection.bg_fill;
                    let drop_rect = rect.shrink(6.0);
                    painter.rect_filled(
                        drop_rect,
                        egui::CornerRadius::same(8),
                        accent.linear_multiply(0.08),
                    );
                    painter.rect_stroke(
                        drop_rect,
                        egui::CornerRadius::same(8),
                        egui::Stroke::new(2.0, accent.linear_multiply(0.8)),
                        egui::StrokeKind::Inside,
                    );
                }

                // 轻提示 Toast（避开底部悬浮控制栏）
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
                        let toast_y = if self.current_path.is_some() || self.siblings.len() > 1 {
                            rect.bottom() - 72.0 - {
                                #[cfg(target_os = "android")]
                                {
                                    if self.siblings.len() > 1 {
                                        0.0
                                    } else {
                                        self.safe_area.bottom as f32
                                    }
                                }
                                #[cfg(not(target_os = "android"))]
                                {
                                    0.0
                                }
                            }
                        } else {
                            rect.bottom() - 28.0 - {
                                #[cfg(target_os = "android")]
                                {
                                    self.safe_area.bottom as f32
                                }
                                #[cfg(not(target_os = "android"))]
                                {
                                    0.0
                                }
                            }
                        };
                        let pos = egui::pos2(rect.center().x, toast_y);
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
        canvas_rect
    }
}

impl eframe::App for ViewerApp {
    fn ui(&mut self, ui: &mut egui::Ui, _frame: &mut eframe::Frame) {
        let ctx = ui.ctx().clone();

        #[cfg(target_os = "android")]
        {
            if self.theme_pref == egui::ThemePreference::System {
                let sys_dark = android::system_is_dark();
                if sys_dark != self.last_system_is_dark {
                    self.last_system_is_dark = sys_dark;
                    apply_theme_preference(&ctx, self.theme_pref);
                }
            }
            let ppp = ctx.pixels_per_point().max(1.0);
            if let Some([top, bottom, left, right]) = android::safe_area() {
                self.safe_area = egui::Margin {
                    top: (top / ppp).ceil() as i8,
                    bottom: (bottom / ppp).ceil() as i8,
                    left: (left / ppp).ceil() as i8,
                    right: (right / ppp).ceil() as i8,
                };
            }
        }

        let dark_mode = ctx.global_style().visuals.dark_mode;
        #[cfg(target_os = "android")]
        if self.last_dark_mode != Some(dark_mode) {
            self.last_dark_mode = Some(dark_mode);
            android::apply_system_bars(dark_mode);
        }

        self.drain_events(&ctx);
        self.handle_shortcuts_and_drops(&ctx);

        let is_narrow = ui.available_width() < 720.0;

        #[cfg(target_os = "android")]
        let top_bar_bottom = self.show_mobile_top_bar(ui, &ctx, is_narrow);

        // 底部安全区占位（仅当显示底栏时避免被系统手势条遮挡）
        #[cfg(target_os = "android")]
        if self.siblings.len() > 1 && self.safe_area.bottom > 0 {
            egui::Panel::bottom("ab_android_bottom_inset")
                .exact_size(self.safe_area.bottom as f32)
                .resizable(false)
                .frame(egui::Frame::NONE.fill(ctx.global_style().visuals.panel_fill))
                .show(ui, |_| {});
        }

        // 底部同目录其他 AB 切换栏（仅在有多个可切换文件时显示）
        if self.siblings.len() > 1 {
            let current_tex_count = if self.loading_meta {
                None
            } else {
                self.metadata.as_ref().map(|_| self.textures.len())
            };
            let out = show_bottom_strip(
                ui,
                &self.siblings,
                self.current_ab_idx,
                current_tex_count,
                &mut self.bottom_cache,
                &mut self.lru_tick,
                &mut self.scroll_bottom_to_current,
                self.lang,
                dark_mode,
                self.show_checkerboard,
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
            let evicted = evict_bottom_lru(
                &mut self.bottom_cache,
                out.visible_start,
                out.visible_end,
                self.current_ab_idx,
            );
            if !evicted.is_empty() {
                self.loader
                    .forget_bottom_indices(self.dir_generation, &evicted);
            }
            if let Some(action) = out.action {
                match action {
                    BottomAction::Select(idx) => {
                        self.select_sibling(idx, InitialTexture::First, &ctx)
                    }
                    #[cfg(not(target_os = "android"))]
                    BottomAction::CopyFirstTexture(idx) => {
                        if let Some(path) = self.siblings.get(idx).cloned() {
                            self.copy_texture_from_bundle(path, 0, &ctx);
                        }
                    }
                    BottomAction::ExportFirstTexture(idx) => {
                        if let Some(path) = self.siblings.get(idx).cloned() {
                            let stem = path
                                .file_stem()
                                .map(|s| s.to_string_lossy().into_owned())
                                .unwrap_or_else(|| "texture".to_owned());
                            self.export_texture_from_bundle(path, 0, stem, &ctx);
                        }
                    }
                    BottomAction::ExportAllTextures(idx) => {
                        if let Some(path) = self.siblings.get(idx).cloned() {
                            self.export_all_textures_from_bundle(path, &ctx);
                        }
                    }
                }
            }
        }

        // 左侧同 AB 多图切换栏（仅在包含多张 Texture2D 时显示；Android 窄屏下改为按需展开）
        let show_sidebar = self.textures.len() > 1 && {
            #[cfg(target_os = "android")]
            {
                !is_narrow || self.mobile_drawer_open
            }
            #[cfg(not(target_os = "android"))]
            {
                let _ = is_narrow;
                true
            }
        };
        if show_sidebar {
            let out = show_sidebar_strip(
                ui,
                &self.textures,
                self.sidebar_filtered_indices.as_deref(),
                self.selected_tex_idx,
                &mut self.sidebar_search,
                &mut self.sidebar_thumbs,
                &mut self.lru_tick,
                &mut self.scroll_sidebar_to_current,
                &mut self.reset_sidebar_scroll_top,
                self.lang,
                dark_mode,
                self.show_checkerboard,
            );
            // 切换新文件尚未加载完成时跳过过滤、调度、淘汰与交互，防止旧索引落到新 generation 上
            if !self.loading_meta {
                if out.search_changed {
                    self.rebuild_sidebar_filter();
                    ctx.request_repaint();
                } else {
                    let schedule_key = (
                        self.primary_generation,
                        self.sidebar_search_revision,
                        out.visible_row_start,
                        out.visible_row_end,
                    );
                    if schedule_key != self.last_scheduled_sidebar_key {
                        self.last_scheduled_sidebar_key = schedule_key;
                        self.loader.schedule_sidebar_visible(
                            self.primary_generation,
                            out.visible_indices.clone(),
                            out.load_candidates,
                        );
                    }
                    let evicted = evict_sidebar_lru(
                        &mut self.sidebar_thumbs,
                        &out.visible_indices,
                        self.selected_tex_idx,
                    );
                    if !evicted.is_empty() {
                        self.loader
                            .forget_sidebar_indices(self.primary_generation, &evicted);
                    }
                }
                if let Some(action) = out.action {
                    match action {
                        SidebarAction::Select(idx) => {
                            self.select_inner_texture(idx, false);
                            #[cfg(target_os = "android")]
                            if is_narrow {
                                self.mobile_drawer_open = false;
                            }
                        }
                        #[cfg(not(target_os = "android"))]
                        SidebarAction::CopyTexture(idx) => {
                            if let Some(path) = self.current_path.clone() {
                                self.copy_texture_from_bundle(path, idx, &ctx);
                            }
                        }
                        SidebarAction::ExportTexture(idx) => {
                            if let Some(path) = self.current_path.clone() {
                                let stem = self
                                    .textures
                                    .get(idx)
                                    .map(|t| t.name.clone())
                                    .unwrap_or_else(|| format!("texture_{idx}"));
                                self.export_texture_from_bundle(path, idx, stem, &ctx);
                            }
                        }
                        SidebarAction::ExportAllTextures => {
                            if let Some(path) = self.current_path.clone() {
                                self.export_all_textures_from_bundle(path, &ctx);
                            }
                        }
                    }
                }
            }
        }

        let canvas_rect = self.show_canvas(ui, dark_mode);
        self.show_floating_controls(&ctx, canvas_rect, dark_mode);
        self.show_tex_info_badge(&ctx, canvas_rect, dark_mode);

        let constrain_rect = {
            let content = ctx.content_rect();
            #[cfg(target_os = "android")]
            {
                let min_x = content.left() + self.safe_area.left as f32;
                let max_x = (content.right() - self.safe_area.right as f32).max(min_x);
                let min_y = top_bar_bottom.max(content.top() + self.safe_area.top as f32);
                let max_y = (content.bottom() - self.safe_area.bottom as f32).max(min_y);
                Rect::from_min_max(egui::pos2(min_x, min_y), egui::pos2(max_x, max_y))
            }
            #[cfg(not(target_os = "android"))]
            {
                content
            }
        };

        show_properties_window(
            &ctx,
            &mut self.show_properties,
            self.lang,
            self.current_path.as_deref(),
            self.metadata.as_ref(),
            self.textures.get(self.selected_tex_idx),
            constrain_rect,
        );
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum VecIcon {
    RotateCcw,
    RotateCw,
    FlipH,
    FlipV,
    ZoomOut,
    ZoomIn,
}

/// 用矢量线段绘制工具栏图标，避免不同平台/ROM 字体缺字显示成豆腐块
fn paint_vec_icon(painter: &egui::Painter, center: egui::Pos2, icon: VecIcon, color: Color32) {
    let stroke = egui::Stroke::new(1.8, color);
    match icon {
        VecIcon::RotateCcw | VecIcon::RotateCw => {
            let arc_stroke = egui::Stroke::new(1.7, color);
            let mirror = if matches!(icon, VecIcon::RotateCw) {
                -1.0_f32
            } else {
                1.0_f32
            };
            let r = 5.5_f32;
            let start_deg = 180.0_f32;
            let end_deg = -132.0_f32;
            let steps = 18;
            let mut pts = Vec::with_capacity(steps + 2);
            for i in 0..=steps {
                let t = i as f32 / steps as f32;
                let a = (start_deg + (end_deg - start_deg) * t).to_radians();
                pts.push(egui::pos2(
                    center.x + a.cos() * r * mirror,
                    center.y + a.sin() * r,
                ));
            }
            // Lucide rotate-ccw / rotate-cw 对称几何：弧线直连直角箭头顶点
            let tip = egui::pos2(center.x - 5.5 * mirror, center.y - 2.45);
            pts.push(tip);
            painter.add(egui::Shape::line(pts, arc_stroke));
            painter.add(egui::Shape::line(
                vec![
                    egui::pos2(center.x - 5.5 * mirror, center.y - 5.5),
                    tip,
                    egui::pos2(center.x - 2.45 * mirror, center.y - 2.45),
                ],
                arc_stroke,
            ));
        }
        VecIcon::FlipH => {
            let half = 5.5_f32;
            let dy = 2.8_f32;
            let head = 2.6_f32;
            let y_top = center.y - dy;
            let y_bot = center.y + dy;
            // 上排向右，下排向左
            painter.hline((center.x - half)..=(center.x + half), y_top, stroke);
            painter.add(egui::Shape::line(
                vec![
                    egui::pos2(center.x + half - head, y_top - head),
                    egui::pos2(center.x + half, y_top),
                    egui::pos2(center.x + half - head, y_top + head),
                ],
                stroke,
            ));
            painter.hline((center.x - half)..=(center.x + half), y_bot, stroke);
            painter.add(egui::Shape::line(
                vec![
                    egui::pos2(center.x - half + head, y_bot - head),
                    egui::pos2(center.x - half, y_bot),
                    egui::pos2(center.x - half + head, y_bot + head),
                ],
                stroke,
            ));
        }
        VecIcon::FlipV => {
            let half = 5.5_f32;
            let dx = 2.8_f32;
            let head = 2.6_f32;
            let x_left = center.x - dx;
            let x_right = center.x + dx;
            // 左列向下，右列向上
            painter.vline(x_left, (center.y - half)..=(center.y + half), stroke);
            painter.add(egui::Shape::line(
                vec![
                    egui::pos2(x_left - head, center.y + half - head),
                    egui::pos2(x_left, center.y + half),
                    egui::pos2(x_left + head, center.y + half - head),
                ],
                stroke,
            ));
            painter.vline(x_right, (center.y - half)..=(center.y + half), stroke);
            painter.add(egui::Shape::line(
                vec![
                    egui::pos2(x_right - head, center.y - half + head),
                    egui::pos2(x_right, center.y - half),
                    egui::pos2(x_right + head, center.y - half + head),
                ],
                stroke,
            ));
        }
        VecIcon::ZoomOut => {
            let half = 5.0_f32;
            painter.hline((center.x - half)..=(center.x + half), center.y, stroke);
        }
        VecIcon::ZoomIn => {
            let half = 5.0_f32;
            painter.hline((center.x - half)..=(center.x + half), center.y, stroke);
            painter.vline(center.x, (center.y - half)..=(center.y + half), stroke);
        }
    }
}

fn apply_theme_preference(ctx: &egui::Context, pref: egui::ThemePreference) {
    #[cfg(target_os = "android")]
    {
        // winit Android 后端未提供 system_theme()，egui 默认会回退暗色，改为显式解析系统夜间模式
        let resolved = match pref {
            egui::ThemePreference::Light => egui::Theme::Light,
            egui::ThemePreference::Dark => egui::Theme::Dark,
            egui::ThemePreference::System => {
                if android::system_is_dark().unwrap_or(false) {
                    egui::Theme::Dark
                } else {
                    egui::Theme::Light
                }
            }
        };
        ctx.set_theme(resolved);
    }
    #[cfg(not(target_os = "android"))]
    {
        ctx.set_theme(pref);
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum NavAction {
    InnerTexture(usize),
    Sibling { index: usize, initial: InitialTexture },
}

fn resolve_prev_action(
    loading_meta: bool,
    selected_tex_idx: usize,
    filtered: Option<&[usize]>,
    current_ab_idx: usize,
) -> Option<NavAction> {
    if !loading_meta {
        match filtered {
            Some(list) if !list.is_empty() => {
                match list.iter().position(|&i| i == selected_tex_idx) {
                    Some(pos) if pos > 0 => return Some(NavAction::InnerTexture(list[pos - 1])),
                    None => return Some(NavAction::InnerTexture(*list.last().unwrap())),
                    Some(_) => {}
                }
            }
            Some(_) => {}
            None if selected_tex_idx > 0 => return Some(NavAction::InnerTexture(selected_tex_idx - 1)),
            None => {}
        }
    }
    if current_ab_idx > 0 {
        Some(NavAction::Sibling {
            index: current_ab_idx - 1,
            initial: InitialTexture::Last,
        })
    } else {
        None
    }
}

fn resolve_next_action(
    loading_meta: bool,
    selected_tex_idx: usize,
    tex_count: usize,
    filtered: Option<&[usize]>,
    current_ab_idx: usize,
    sibling_count: usize,
) -> Option<NavAction> {
    if !loading_meta {
        match filtered {
            Some(list) if !list.is_empty() => {
                match list.iter().position(|&i| i == selected_tex_idx) {
                    Some(pos) if pos + 1 < list.len() => {
                        return Some(NavAction::InnerTexture(list[pos + 1]));
                    }
                    None => return Some(NavAction::InnerTexture(list[0])),
                    Some(_) => {}
                }
            }
            Some(_) => {}
            None if selected_tex_idx + 1 < tex_count => {
                return Some(NavAction::InnerTexture(selected_tex_idx + 1));
            }
            None => {}
        }
    }
    if current_ab_idx + 1 < sibling_count {
        Some(NavAction::Sibling {
            index: current_ab_idx + 1,
            initial: InitialTexture::First,
        })
    } else {
        None
    }
}

pub(crate) fn style_context_menu(ui: &mut egui::Ui) {
    ui.set_min_width(156.0);
    let style = ui.style_mut();
    style.spacing.item_spacing = Vec2::new(8.0, 4.0);
    style.spacing.button_padding = Vec2::new(10.0, 5.0);
    style.visuals.menu_corner_radius = egui::CornerRadius::ZERO;
    style.visuals.widgets.inactive.corner_radius = egui::CornerRadius::ZERO;
    style.visuals.widgets.hovered.corner_radius = egui::CornerRadius::ZERO;
    style.visuals.widgets.active.corner_radius = egui::CornerRadius::ZERO;
    style.visuals.widgets.open.corner_radius = egui::CornerRadius::ZERO;
}

fn unique_png_name(base: &str, used_lower: &mut HashSet<String>) -> String {
    let candidate = format!("{base}.png");
    if used_lower.insert(candidate.to_ascii_lowercase()) {
        return candidate;
    }
    let mut n = 2usize;
    loop {
        let candidate = format!("{base}_{n}.png");
        if used_lower.insert(candidate.to_ascii_lowercase()) {
            return candidate;
        }
        n += 1;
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

#[cfg(not(target_os = "android"))]
fn load_window_icon() -> egui::IconData {
    #[cfg(target_os = "macos")]
    {
        // 在 .app bundle 内运行时返回空 IconData，让 eframe 跳过 setApplicationIconImage
        // 以保留 AppIcon.icns 原生 Dock 图标，避免被默认 egui 图标覆盖
        let in_app_bundle = std::env::current_exe()
            .ok()
            .and_then(|p| {
                let macos_dir = p.parent()?;
                let contents_dir = macos_dir.parent()?;
                let app_dir = contents_dir.parent()?;
                Some(
                    macos_dir.file_name()? == "MacOS"
                        && contents_dir.file_name()? == "Contents"
                        && app_dir.extension()? == "app",
                )
            })
            .unwrap_or(false);
        if in_app_bundle {
            return egui::IconData::default();
        }
        return eframe::icon_data::from_png_bytes(include_bytes!("../../../assets/icon-macos.png"))
            .expect("embedded icon-macos.png must be valid PNG");
    }
    #[cfg(not(target_os = "macos"))]
    {
        eframe::icon_data::from_png_bytes(include_bytes!("../../../assets/icon.png"))
            .expect("embedded icon.png must be valid PNG")
    }
}

#[cfg(not(target_os = "android"))]
pub fn run_desktop() -> eframe::Result<()> {
    #[cfg(target_os = "macos")]
    let macos_open_rx = macos_open::install_open_documents_handler();

    let initial_path = std::env::args_os()
        .nth(1)
        .filter(|a| !a.to_string_lossy().starts_with("-psn_"))
        .map(|a| ab_core::parse_input_path(&a));
    let lang = Lang::detect();

    let viewport = egui::ViewportBuilder::default()
        .with_title(lang.app_title())
        .with_inner_size([1100.0, 760.0])
        .with_min_inner_size([520.0, 380.0])
        .with_drag_and_drop(true)
        .with_icon(load_window_icon())
        .with_app_id("AssetBundleViewer");

    let options = eframe::NativeOptions {
        viewport,
        ..Default::default()
    };

    eframe::run_native(
        "AssetBundleViewer",
        options,
        Box::new(move |cc| {
            // 加载持久化设置并立即应用主题，同时取消两套主题下的菜单外框圆角
            let settings = AppSettings::load();
            apply_theme_preference(&cc.egui_ctx, settings.theme);
            for theme in [egui::Theme::Dark, egui::Theme::Light] {
                cc.egui_ctx.style_mut_of(theme, |style| {
                    style.visuals.menu_corner_radius = egui::CornerRadius::ZERO;
                });
            }
            #[cfg(target_os = "macos")]
            let app = ViewerApp::new(cc, initial_path, settings, macos_open_rx);
            #[cfg(not(target_os = "macos"))]
            let app = ViewerApp::new(cc, initial_path, settings);
            Ok(Box::new(app))
        }),
    )
}

#[cfg(target_os = "android")]
#[unsafe(no_mangle)]
pub fn android_main(app: winit::platform::android::activity::AndroidApp) {
    if let Err(err) = run_android(app) {
        eprintln!("AssetBundleViewer Android 启动失败: {err}");
    }
}

#[cfg(target_os = "android")]
fn run_android(app: winit::platform::android::activity::AndroidApp) -> eframe::Result<()> {
    android::init(app.clone());
    let options = eframe::NativeOptions {
        android_app: Some(app),
        ..Default::default()
    };

    eframe::run_native(
        "AssetBundleViewer",
        options,
        Box::new(move |cc| {
            android::register_egui_context(cc.egui_ctx.clone());
            configure_android_fonts(&cc.egui_ctx);
            let settings = AppSettings::load();
            apply_theme_preference(&cc.egui_ctx, settings.theme);
            for theme in [egui::Theme::Dark, egui::Theme::Light] {
                cc.egui_ctx.style_mut_of(theme, |style| {
                    style.visuals.menu_corner_radius = egui::CornerRadius::ZERO;
                });
            }
            let dark_mode = cc.egui_ctx.global_style().visuals.dark_mode;
            android::apply_system_bars(dark_mode);
            Ok(Box::new(ViewerApp::new(cc, None, settings)))
        }),
    )
}

#[cfg(target_os = "android")]
fn configure_android_fonts(ctx: &egui::Context) {
    let mut fonts = egui::FontDefinitions::default();
    let mut added_cjk = Vec::new();
    let mut added_sym = Vec::new();

    // Android 禁用 fontconfig/system_fonts，直接加载系统内置 CJK 与符号字体，避免中文及控制栏图标缺字
    for (key, path, index) in [
        ("noto-cjk-android", "/system/fonts/NotoSansCJK-Regular.ttc", 2u32),
        ("noto-sc-android", "/system/fonts/NotoSansSC-Regular.otf", 0u32),
        ("droid-fallback", "/system/fonts/DroidSansFallback.ttf", 0u32),
    ] {
        if let Ok(bytes) = std::fs::read(path) {
            fonts.font_data.insert(
                key.to_owned(),
                egui::FontData::from_blob(std::sync::Arc::new(bytes), index).into(),
            );
            added_cjk.push(key.to_owned());
        }
    }

    for (key, path) in [
        ("noto-symbols2", "/system/fonts/NotoSansSymbols2-Regular.ttf"),
        ("noto-symbols", "/system/fonts/NotoSansSymbols-Regular.ttf"),
    ] {
        if let Ok(bytes) = std::fs::read(path) {
            fonts.font_data.insert(
                key.to_owned(),
                egui::FontData::from_blob(std::sync::Arc::new(bytes), 0).into(),
            );
            added_sym.push(key.to_owned());
        }
    }

    let prop = fonts
        .families
        .entry(egui::FontFamily::Proportional)
        .or_default();
    for key in added_cjk.iter().rev() {
        prop.insert(0, key.clone());
    }
    for key in &added_sym {
        prop.push(key.clone());
    }
    let mono = fonts
        .families
        .entry(egui::FontFamily::Monospace)
        .or_default();
    for key in added_cjk {
        mono.push(key);
    }
    ctx.set_fonts(fonts);
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn single_file_multi_texture_navigation() {
        assert_eq!(resolve_prev_action(false, 0, None, 0), None);
        assert_eq!(
            resolve_prev_action(false, 2, None, 0),
            Some(NavAction::InnerTexture(1))
        );
        assert_eq!(
            resolve_next_action(false, 0, 3, None, 0, 1),
            Some(NavAction::InnerTexture(1))
        );
        assert_eq!(resolve_next_action(false, 2, 3, None, 0, 1), None);
    }

    #[test]
    fn multi_file_multi_texture_boundary_jumps() {
        // 第一张再往前 -> 上一个文件的最后一张
        assert_eq!(
            resolve_prev_action(false, 0, None, 2),
            Some(NavAction::Sibling {
                index: 1,
                initial: InitialTexture::Last,
            })
        );
        // 中间 -> 当前文件内切换
        assert_eq!(
            resolve_prev_action(false, 1, None, 2),
            Some(NavAction::InnerTexture(0))
        );
        assert_eq!(
            resolve_next_action(false, 1, 3, None, 2, 4),
            Some(NavAction::InnerTexture(2))
        );
        // 最后一张再往后 -> 下一个文件的第一张
        assert_eq!(
            resolve_next_action(false, 2, 3, None, 2, 4),
            Some(NavAction::Sibling {
                index: 3,
                initial: InitialTexture::First,
            })
        );
    }

    #[test]
    fn multi_file_single_texture_navigation() {
        assert_eq!(
            resolve_prev_action(false, 0, None, 1),
            Some(NavAction::Sibling {
                index: 0,
                initial: InitialTexture::Last,
            })
        );
        assert_eq!(
            resolve_next_action(false, 0, 1, None, 1, 3),
            Some(NavAction::Sibling {
                index: 2,
                initial: InitialTexture::First,
            })
        );
    }

    #[test]
    fn filtered_navigation_follows_matching_indices() {
        let filtered = [2usize, 5, 9];
        // 当前选中项在过滤结果中间
        assert_eq!(
            resolve_prev_action(false, 5, Some(&filtered), 1),
            Some(NavAction::InnerTexture(2))
        );
        assert_eq!(
            resolve_next_action(false, 5, 10, Some(&filtered), 1, 3),
            Some(NavAction::InnerTexture(9))
        );
        // 到达过滤结果首/尾边界时跨文件跳转
        assert_eq!(
            resolve_prev_action(false, 2, Some(&filtered), 1),
            Some(NavAction::Sibling {
                index: 0,
                initial: InitialTexture::Last,
            })
        );
        assert_eq!(
            resolve_next_action(false, 9, 10, Some(&filtered), 1, 3),
            Some(NavAction::Sibling {
                index: 2,
                initial: InitialTexture::First,
            })
        );
        // 当前选中项不在过滤结果内：左跳末条匹配，右跳首条匹配
        assert_eq!(
            resolve_prev_action(false, 4, Some(&filtered), 1),
            Some(NavAction::InnerTexture(9))
        );
        assert_eq!(
            resolve_next_action(false, 4, 10, Some(&filtered), 1, 3),
            Some(NavAction::InnerTexture(2))
        );
        // 过滤结果为空时直接跨文件跳转
        assert_eq!(
            resolve_next_action(false, 4, 10, Some(&[]), 1, 3),
            Some(NavAction::Sibling {
                index: 2,
                initial: InitialTexture::First,
            })
        );
    }

    #[cfg(not(target_os = "android"))]
    #[test]
    fn embedded_window_icon_loads() {
        let icon = load_window_icon();
        assert!(icon.width > 0 && icon.height > 0);
        assert_eq!(icon.rgba.len(), (icon.width * icon.height * 4) as usize);
        #[cfg(not(target_os = "macos"))]
        assert_eq!((icon.width, icon.height), (426, 426));
    }

    #[test]
    fn loading_meta_skips_inner_texture_indices() {
        assert_eq!(
            resolve_prev_action(true, 5, None, 2),
            Some(NavAction::Sibling {
                index: 1,
                initial: InitialTexture::Last,
            })
        );
        assert_eq!(
            resolve_next_action(true, 0, 5, None, 2, 4),
            Some(NavAction::Sibling {
                index: 3,
                initial: InitialTexture::First,
            })
        );
    }
}
