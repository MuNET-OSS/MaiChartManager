use sys_locale::get_locale;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Lang {
    Zh,
    En,
}

impl Lang {
    pub fn detect() -> Self {
        let locale = get_locale().unwrap_or_default().to_ascii_lowercase();
        if locale.starts_with("zh") {
            Self::Zh
        } else {
            Self::En
        }
    }

    pub fn app_title(self) -> &'static str {
        match self {
            Self::Zh => "AssetBundle 查看器",
            Self::En => "AssetBundle Viewer",
        }
    }

    pub fn open_file_ellipsis(self) -> &'static str {
        match self {
            Self::Zh => "打开文件...",
            Self::En => "Open File...",
        }
    }

    pub fn settings(self) -> &'static str {
        match self {
            Self::Zh => "设置",
            Self::En => "Settings",
        }
    }

    pub fn theme_system(self) -> &'static str {
        match self {
            Self::Zh => "跟随系统",
            Self::En => "System",
        }
    }

    pub fn theme_light(self) -> &'static str {
        match self {
            Self::Zh => "亮色",
            Self::En => "Light",
        }
    }

    pub fn theme_dark(self) -> &'static str {
        match self {
            Self::Zh => "暗色",
            Self::En => "Dark",
        }
    }

    pub fn checkerboard_bg(self) -> &'static str {
        match self {
            Self::Zh => "透明棋盘格",
            Self::En => "Checkerboard",
        }
    }

    pub fn fit_window(self) -> &'static str {
        match self {
            Self::Zh => "适应窗口",
            Self::En => "Fit",
        }
    }

    pub fn rotate_ccw(self) -> &'static str {
        match self {
            Self::Zh => "逆时针旋转 90° (Shift+R)",
            Self::En => "Rotate Left 90° (Shift+R)",
        }
    }

    pub fn rotate_cw(self) -> &'static str {
        match self {
            Self::Zh => "顺时针旋转 90° (R)",
            Self::En => "Rotate Right 90° (R)",
        }
    }

    pub fn flip_h(self) -> &'static str {
        match self {
            Self::Zh => "水平翻转 (H)",
            Self::En => "Flip Horizontal (H)",
        }
    }

    pub fn flip_v(self) -> &'static str {
        match self {
            Self::Zh => "垂直翻转 (V)",
            Self::En => "Flip Vertical (V)",
        }
    }

    pub fn zoom_out(self) -> &'static str {
        match self {
            Self::Zh => "缩小 (-)",
            Self::En => "Zoom Out (-)",
        }
    }

    pub fn zoom_in(self) -> &'static str {
        match self {
            Self::Zh => "放大 (+)",
            Self::En => "Zoom In (+)",
        }
    }

    pub fn actual_size(self) -> &'static str {
        match self {
            Self::Zh => "100%",
            Self::En => "100%",
        }
    }

    pub fn properties(self) -> &'static str {
        match self {
            Self::Zh => "属性",
            Self::En => "Properties",
        }
    }

    pub fn properties_ellipsis(self) -> &'static str {
        match self {
            Self::Zh => "属性...",
            Self::En => "Properties...",
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn copy_image(self) -> &'static str {
        match self {
            Self::Zh => "复制图片",
            Self::En => "Copy Image",
        }
    }

    #[cfg(target_os = "android")]
    pub fn share_image(self) -> &'static str {
        match self {
            Self::Zh => "分享图片",
            Self::En => "Share Image",
        }
    }

    #[cfg(target_os = "android")]
    pub fn open_short(self) -> &'static str {
        match self {
            Self::Zh => "打开",
            Self::En => "Open",
        }
    }

    #[cfg(target_os = "android")]
    pub fn more_actions(self) -> &'static str {
        match self {
            Self::Zh => "更多",
            Self::En => "More",
        }
    }

    #[cfg(target_os = "android")]
    pub fn texture_list(self) -> &'static str {
        match self {
            Self::Zh => "贴图列表",
            Self::En => "Textures",
        }
    }

    pub fn export_png(self) -> &'static str {
        match self {
            Self::Zh => "导出为 PNG...",
            Self::En => "Export as PNG...",
        }
    }

    pub fn export_all_png(self) -> &'static str {
        match self {
            Self::Zh => "导出全部为 PNG...",
            Self::En => "Export All as PNG...",
        }
    }

    pub fn exported_all(self, count: usize) -> String {
        match self {
            Self::Zh => format!("已导出 {count} 张 PNG"),
            Self::En => format!("Exported {count} PNGs"),
        }
    }

    pub fn err_no_texture(self) -> &'static str {
        match self {
            Self::Zh => "此文件不包含 Texture2D",
            Self::En => "This file contains no Texture2D",
        }
    }

    pub fn no_file_hint(self) -> &'static str {
        #[cfg(target_os = "android")]
        {
            match self {
                Self::Zh => "点击下方按钮打开，或从文件管理器选择 Unity AssetBundle",
                Self::En => "Open a Unity AssetBundle file here or from a file manager",
            }
        }
        #[cfg(not(target_os = "android"))]
        {
            match self {
                Self::Zh => "拖入或打开 Unity AssetBundle 文件 (.ab / .bundle / .unity3d / .assetbundle)",
                Self::En => "Drop or open a Unity AssetBundle file (.ab / .bundle / .unity3d / .assetbundle)",
            }
        }
    }

    pub fn no_texture_hint(self) -> &'static str {
        match self {
            Self::Zh => "此 AssetBundle 不包含 Texture2D 资产",
            Self::En => "This AssetBundle contains no Texture2D assets",
        }
    }

    pub fn loading(self) -> &'static str {
        match self {
            Self::Zh => "正在加载...",
            Self::En => "Loading...",
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn file_filter_name(self) -> &'static str {
        match self {
            Self::Zh => "Unity AssetBundle",
            Self::En => "Unity AssetBundle",
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn png_filter_name(self) -> &'static str {
        match self {
            Self::Zh => "PNG 图片",
            Self::En => "PNG Image",
        }
    }

    pub fn prop_section_file(self) -> &'static str {
        match self {
            Self::Zh => "文件",
            Self::En => "File",
        }
    }

    pub fn prop_name(self) -> &'static str {
        match self {
            Self::Zh => "名称",
            Self::En => "Name",
        }
    }

    pub fn prop_directory(self) -> &'static str {
        match self {
            Self::Zh => "目录",
            Self::En => "Directory",
        }
    }

    pub fn prop_size(self) -> &'static str {
        match self {
            Self::Zh => "大小",
            Self::En => "Size",
        }
    }

    pub fn prop_section_bundle(self) -> &'static str {
        match self {
            Self::Zh => "AssetBundle",
            Self::En => "AssetBundle",
        }
    }

    pub fn prop_format_sig(self) -> &'static str {
        match self {
            Self::Zh => "格式签名",
            Self::En => "Signature",
        }
    }

    pub fn prop_bundle_ver(self) -> &'static str {
        match self {
            Self::Zh => "Bundle 版本",
            Self::En => "Bundle Version",
        }
    }

    pub fn prop_unity_ver(self) -> &'static str {
        match self {
            Self::Zh => "Unity 版本",
            Self::En => "Unity Version",
        }
    }

    pub fn prop_compression(self) -> &'static str {
        match self {
            Self::Zh => "压缩方式",
            Self::En => "Compression",
        }
    }

    pub fn prop_platform(self) -> &'static str {
        match self {
            Self::Zh => "目标平台",
            Self::En => "Target Platform",
        }
    }

    pub fn prop_subfiles(self) -> &'static str {
        match self {
            Self::Zh => "子文件数",
            Self::En => "Sub-files",
        }
    }

    pub fn prop_section_texture(self) -> &'static str {
        match self {
            Self::Zh => "当前贴图",
            Self::En => "Current Texture2D",
        }
    }

    pub fn prop_container_path(self) -> &'static str {
        match self {
            Self::Zh => "容器路径",
            Self::En => "Container Path",
        }
    }

    pub fn prop_dimensions(self) -> &'static str {
        match self {
            Self::Zh => "尺寸",
            Self::En => "Dimensions",
        }
    }

    pub fn prop_tex_format(self) -> &'static str {
        match self {
            Self::Zh => "贴图格式",
            Self::En => "Format",
        }
    }

    pub fn prop_mips(self) -> &'static str {
        match self {
            Self::Zh => "Mip 级数",
            Self::En => "Mip Levels",
        }
    }

    pub fn prop_section_assets(self) -> &'static str {
        match self {
            Self::Zh => "资产统计",
            Self::En => "Assets",
        }
    }

    pub fn prop_total_objects(self) -> &'static str {
        match self {
            Self::Zh => "总计",
            Self::En => "Total",
        }
    }

    pub fn prop_asset_type(self) -> &'static str {
        match self {
            Self::Zh => "类型",
            Self::En => "Type",
        }
    }

    pub fn prop_asset_count(self) -> &'static str {
        match self {
            Self::Zh => "数量",
            Self::En => "Count",
        }
    }

    pub fn unknown(self) -> &'static str {
        match self {
            Self::Zh => "未知",
            Self::En => "Unknown",
        }
    }

    pub fn err_open(self, msg: &str) -> String {
        match self {
            Self::Zh => format!("打开失败: {msg}"),
            Self::En => format!("Failed to open: {msg}"),
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn err_copy(self, msg: &str) -> String {
        match self {
            Self::Zh => format!("复制失败: {msg}"),
            Self::En => format!("Failed to copy: {msg}"),
        }
    }

    pub fn err_export(self, msg: &str) -> String {
        match self {
            Self::Zh => format!("导出失败: {msg}"),
            Self::En => format!("Failed to export: {msg}"),
        }
    }

    #[cfg(target_os = "android")]
    pub fn err_share(self, msg: &str) -> String {
        match self {
            Self::Zh => format!("分享失败: {msg}"),
            Self::En => format!("Failed to share: {msg}"),
        }
    }

    #[cfg(target_os = "android")]
    pub fn saved_to_gallery(self) -> &'static str {
        match self {
            Self::Zh => "已保存到相册",
            Self::En => "Saved to Pictures",
        }
    }

    pub fn err_save_settings(self, msg: &str) -> String {
        match self {
            Self::Zh => format!("保存设置失败: {msg}"),
            Self::En => format!("Failed to save settings: {msg}"),
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn copied(self) -> &'static str {
        match self {
            Self::Zh => "已复制到剪贴板",
            Self::En => "Copied to clipboard",
        }
    }

    #[cfg(not(target_os = "android"))]
    pub fn exported(self) -> &'static str {
        match self {
            Self::Zh => "已导出 PNG",
            Self::En => "Exported PNG",
        }
    }

    pub fn prev_ab(self) -> &'static str {
        match self {
            Self::Zh => "上一个文件 (←)",
            Self::En => "Previous File (←)",
        }
    }

    pub fn next_ab(self) -> &'static str {
        match self {
            Self::Zh => "下一个文件 (→)",
            Self::En => "Next File (→)",
        }
    }

    pub fn prev_image(self) -> &'static str {
        match self {
            Self::Zh => "上一张 (←)",
            Self::En => "Previous (←)",
        }
    }

    pub fn next_image(self) -> &'static str {
        match self {
            Self::Zh => "下一张 (→)",
            Self::En => "Next (→)",
        }
    }

    pub fn search_textures_hint(self) -> &'static str {
        match self {
            Self::Zh => "搜索名称或路径...",
            Self::En => "Search name or path...",
        }
    }

    pub fn clear_search(self) -> &'static str {
        match self {
            Self::Zh => "清除搜索",
            Self::En => "Clear search",
        }
    }

    pub fn no_search_results(self) -> &'static str {
        match self {
            Self::Zh => "无匹配结果",
            Self::En => "No matches",
        }
    }
}
