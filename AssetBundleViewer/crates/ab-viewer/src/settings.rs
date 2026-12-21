use std::path::PathBuf;

use eframe::egui;

/// 需要跨重启保留的用户设置
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AppSettings {
    pub theme: egui::ThemePreference,
    pub show_checkerboard: bool,
}

impl Default for AppSettings {
    fn default() -> Self {
        Self {
            theme: egui::ThemePreference::System,
            show_checkerboard: true,
        }
    }
}

impl AppSettings {
    pub fn load() -> Self {
        if let Some(path) = config_path() {
            if let Ok(content) = std::fs::read_to_string(&path) {
                return Self::parse(&content);
            }
        }
        #[cfg(target_os = "macos")]
        if let Some(legacy) = legacy_macos_config_path() {
            if let Ok(content) = std::fs::read_to_string(&legacy) {
                return Self::parse(&content);
            }
        }
        Self::default()
    }

    pub fn save(&self) -> std::io::Result<()> {
        let Some(path) = config_path() else {
            return Err(std::io::Error::new(
                std::io::ErrorKind::NotFound,
                "config directory unavailable",
            ));
        };
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent)?;
        }
        std::fs::write(path, self.serialize())
    }

    fn parse(content: &str) -> Self {
        let mut settings = Self::default();
        for line in content.lines() {
            let line = line.trim();
            if line.is_empty() || line.starts_with('#') {
                continue;
            }
            let Some((key, val)) = line.split_once('=') else {
                continue;
            };
            let key = key.trim();
            let val = val.trim();
            match key {
                "theme" => {
                    settings.theme = match val {
                        "light" => egui::ThemePreference::Light,
                        "dark" => egui::ThemePreference::Dark,
                        _ => egui::ThemePreference::System,
                    };
                }
                "checkerboard" => match val {
                    "true" | "1" => settings.show_checkerboard = true,
                    "false" | "0" => settings.show_checkerboard = false,
                    _ => {}
                },
                _ => {}
            }
        }
        settings
    }

    fn serialize(&self) -> String {
        let theme = match self.theme {
            egui::ThemePreference::Light => "light",
            egui::ThemePreference::Dark => "dark",
            egui::ThemePreference::System => "system",
        };
        format!(
            "theme={theme}\ncheckerboard={}\n",
            self.show_checkerboard
        )
    }
}

fn config_path() -> Option<PathBuf> {
    #[cfg(windows)]
    {
        if let Some(appdata) = std::env::var_os("APPDATA") {
            return Some(PathBuf::from(appdata).join("AssetBundleViewer").join("settings.ini"));
        }
        std::env::var_os("USERPROFILE").map(|p| {
            PathBuf::from(p)
                .join("AppData")
                .join("Roaming")
                .join("AssetBundleViewer")
                .join("settings.ini")
        })
    }
    #[cfg(target_os = "macos")]
    {
        std::env::var_os("HOME").map(|h| {
            PathBuf::from(h)
                .join("Library")
                .join("Application Support")
                .join("AssetBundleViewer")
                .join("settings.ini")
        })
    }
    #[cfg(not(any(windows, target_os = "macos")))]
    {
        if let Some(xdg) = std::env::var_os("XDG_CONFIG_HOME") {
            if !xdg.is_empty() {
                return Some(PathBuf::from(xdg).join("AssetBundleViewer").join("settings.ini"));
            }
        }
        std::env::var_os("HOME").map(|h| {
            PathBuf::from(h)
                .join(".config")
                .join("AssetBundleViewer")
                .join("settings.ini")
        })
    }
}

#[cfg(target_os = "macos")]
fn legacy_macos_config_path() -> Option<PathBuf> {
    if let Some(xdg) = std::env::var_os("XDG_CONFIG_HOME") {
        if !xdg.is_empty() {
            return Some(PathBuf::from(xdg).join("AssetBundleViewer").join("settings.ini"));
        }
    }
    std::env::var_os("HOME").map(|h| {
        PathBuf::from(h)
            .join(".config")
            .join("AssetBundleViewer")
            .join("settings.ini")
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn settings_round_trip() {
        for theme in [
            egui::ThemePreference::System,
            egui::ThemePreference::Light,
            egui::ThemePreference::Dark,
        ] {
            for show_checkerboard in [true, false] {
                let s = AppSettings {
                    theme,
                    show_checkerboard,
                };
                let parsed = AppSettings::parse(&s.serialize());
                assert_eq!(parsed, s);
            }
        }
    }

    #[test]
    fn invalid_input_falls_back_to_defaults() {
        let parsed = AppSettings::parse("# comment\ntheme=bogus\ncheckerboard=maybe\nbadline\n");
        assert_eq!(parsed, AppSettings::default());
    }
}
