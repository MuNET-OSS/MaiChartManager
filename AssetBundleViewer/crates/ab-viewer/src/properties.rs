use std::time::Instant;

use ab_core::BundleMetadata;
use eframe::egui;

use crate::i18n::Lang;

pub const FADE_DURATION_SECS: f32 = 0.20;

/// 计算 0.0–1.0 的淡入不透明度，动画未结束时会自动请求重绘
pub fn fade_alpha(loaded_at: Instant, ctx: &egui::Context) -> f32 {
    let elapsed = loaded_at.elapsed().as_secs_f32();
    if elapsed >= FADE_DURATION_SECS {
        1.0
    } else {
        ctx.request_repaint();
        let t = (elapsed / FADE_DURATION_SECS).clamp(0.0, 1.0);
        // ease-out cubic
        1.0 - (1.0 - t).powi(3)
    }
}

/// 格式化文件大小
pub fn format_bytes(bytes: u64) -> String {
    const KB: f64 = 1024.0;
    const MB: f64 = KB * 1024.0;
    const GB: f64 = MB * 1024.0;
    let b = bytes as f64;
    if b >= GB {
        format!("{:.2} GB", b / GB)
    } else if b >= MB {
        format!("{:.2} MB", b / MB)
    } else if b >= KB {
        format!("{:.1} KB", b / KB)
    } else {
        format!("{bytes} B")
    }
}

/// 属性浮动窗口
pub fn show_properties_window(
    ctx: &egui::Context,
    open: &mut bool,
    lang: Lang,
    file_path: Option<&std::path::Path>,
    metadata: Option<&BundleMetadata>,
    current_tex: Option<&ab_core::TextureDescriptor>,
    constrain_rect: egui::Rect,
) {
    if !*open {
        return;
    }

    let max_w = (constrain_rect.width() - 16.0).clamp(220.0, 420.0);
    let max_h = (constrain_rect.height() - 16.0).clamp(200.0, 520.0);
    let default_w = max_w.min(360.0);
    let default_pos = egui::pos2(
        (constrain_rect.center().x - default_w * 0.5).max(constrain_rect.left() + 8.0),
        constrain_rect.top() + 8.0,
    );

    egui::Window::new(lang.properties())
        .open(open)
        .resizable(true)
        .constrain_to(constrain_rect)
        .default_pos(default_pos)
        .default_width(default_w)
        .max_width(max_w)
        .max_height(max_h)
        .show(ctx, |ui| {
            egui::ScrollArea::vertical().show(ui, |ui| {
                ui.heading(lang.prop_section_file());
                egui::Grid::new("prop_file_grid")
                    .num_columns(2)
                    .spacing([12.0, 4.0])
                    .show(ui, |ui| {
                        if let Some(path) = file_path {
                            let name = path
                                .file_name()
                                .map(|n| n.to_string_lossy().into_owned())
                                .unwrap_or_default();
                            let dir = path
                                .parent()
                                .map(|d| d.to_string_lossy().into_owned())
                                .unwrap_or_default();
                            ui.strong(lang.prop_name());
                            ui.label(name);
                            ui.end_row();
                            ui.strong(lang.prop_directory());
                            ui.add(egui::Label::new(dir).wrap());
                            ui.end_row();
                        }
                        if let Some(meta) = metadata {
                            ui.strong(lang.prop_size());
                            ui.label(format_bytes(meta.file_size));
                            ui.end_row();
                        }
                    });

                if let Some(meta) = metadata {
                    ui.add_space(10.0);
                    ui.heading(lang.prop_section_bundle());
                    egui::Grid::new("prop_bundle_grid")
                        .num_columns(2)
                        .spacing([12.0, 4.0])
                        .show(ui, |ui| {
                            ui.strong(lang.prop_format_sig());
                            ui.label(meta.signature.as_deref().unwrap_or(lang.unknown()));
                            ui.end_row();

                            if let Some(ver) = meta.bundle_version {
                                ui.strong(lang.prop_bundle_ver());
                                ui.label(ver.to_string());
                                ui.end_row();
                            }

                            ui.strong(lang.prop_unity_ver());
                            ui.label(meta.unity_version.as_deref().unwrap_or(lang.unknown()));
                            ui.end_row();

                            if let Some(comp) = meta.compression.as_deref() {
                                ui.strong(lang.prop_compression());
                                ui.label(comp);
                                ui.end_row();
                            }

                            if let Some(plat) = meta.target_platform.as_deref() {
                                ui.strong(lang.prop_platform());
                                ui.label(plat);
                                ui.end_row();
                            }

                            ui.strong(lang.prop_subfiles());
                            ui.label(meta.subfile_count.to_string());
                            ui.end_row();
                        });
                }

                if let Some(tex) = current_tex {
                    ui.add_space(10.0);
                    ui.heading(lang.prop_section_texture());
                    egui::Grid::new("prop_tex_grid")
                        .num_columns(2)
                        .spacing([12.0, 4.0])
                        .show(ui, |ui| {
                            ui.strong(lang.prop_name());
                            ui.add(egui::Label::new(&tex.name).wrap());
                            ui.end_row();

                            ui.strong(lang.prop_container_path());
                            ui.add(
                                egui::Label::new(tex.container_path.as_deref().unwrap_or("—"))
                                    .wrap(),
                            );
                            ui.end_row();

                            ui.strong(lang.prop_dimensions());
                            ui.label(format!("{} × {}", tex.width, tex.height));
                            ui.end_row();

                            ui.strong(lang.prop_tex_format());
                            ui.label(&tex.format_name);
                            ui.end_row();

                            ui.strong(lang.prop_mips());
                            ui.label(tex.mip_count.to_string());
                            ui.end_row();
                        });
                }

                if let Some(meta) = metadata {
                    ui.add_space(10.0);
                    ui.heading(format!(
                        "{} ({}: {})",
                        lang.prop_section_assets(),
                        lang.prop_total_objects(),
                        meta.total_objects
                    ));
                    egui::Grid::new("prop_assets_grid")
                        .num_columns(2)
                        .striped(true)
                        .spacing([24.0, 3.0])
                        .show(ui, |ui| {
                            ui.strong(lang.prop_asset_type());
                            ui.strong(lang.prop_asset_count());
                            ui.end_row();
                            for (class_name, count) in &meta.asset_counts {
                                ui.label(class_name);
                                ui.label(count.to_string());
                                ui.end_row();
                            }
                        });
                }
            });
        });
}
