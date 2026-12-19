use std::collections::{HashMap, HashSet};
use std::io;
use std::path::Path;
use std::sync::Arc;

use unity_rs_core::bundle::{BundleHeader, UnityFsBundle};
use unity_rs_core::endian::EndianReader;
use unity_rs_core::loader::{AssetCollection, AssetLoadOptions};
use unity_rs_core::serialized::{
    ASSET_BUNDLE_CLASS_ID, ContainerMetadataReadLimits, RESOURCE_MANAGER_CLASS_ID, SerializedFile,
};
use unity_rs_core::source::Region;
use unity_rs_core::studio::Studio;
use unity_rs_core::texture::{TEXTURE_2D_CLASS_ID, Texture2D, TextureReadLimits, read_texture2d};

use crate::class_ids::{class_id_name, target_platform_name, texture_format_name};
use crate::mipmap::{
    MipChain, PremulRgbaImage, StraightRgbaImage, flip_vertical_rgba, resize_fit_premul,
    resize_fit_straight,
};

#[derive(Debug, thiserror::Error)]
pub enum AbError {
    #[error("无法读取文件: {0}")]
    Io(#[from] io::Error),
    #[error("AssetBundle 解析失败: {0}")]
    Parse(#[from] unity_rs_core::Error),
    #[error("PNG 编码失败: {0}")]
    Image(#[from] image::ImageError),
    #[error("Texture2D 索引越界: {0}")]
    InvalidTextureIndex(usize),
}

pub type Result<T> = std::result::Result<T, AbError>;

/// AssetBundle 基础信息与资产分类统计
#[derive(Debug, Clone)]
pub struct BundleMetadata {
    pub file_size: u64,
    pub signature: Option<String>,
    pub bundle_version: Option<u32>,
    pub unity_version: Option<String>,
    pub compression: Option<String>,
    pub target_platform: Option<String>,
    pub subfile_count: usize,
    pub total_objects: usize,
    pub asset_counts: Vec<(String, usize)>,
}

/// 单个 Texture2D 资产的描述信息
#[derive(Debug, Clone)]
pub struct TextureDescriptor {
    pub index: usize,
    pub file_index: usize,
    pub object_index: usize,
    pub path_id: i64,
    pub name: String,
    pub container_path: Option<String>,
    pub width: u32,
    pub height: u32,
    pub format_name: String,
    pub mip_count: u32,
}

impl TextureDescriptor {
    pub fn is_alpha8(&self) -> bool {
        self.format_name == "Alpha8"
    }
}

/// 解码后的 Texture2D（自顶向下行序，含直通 RGBA 与预乘 MipChain）
#[derive(Debug, Clone)]
pub struct DecodedTexture {
    pub width: u32,
    pub height: u32,
    pub straight_rgba: Vec<u8>,
    pub mip_chain: MipChain,
}

/// 缩略图快速探测结果
#[derive(Debug, Clone)]
pub struct ThumbnailProbe {
    pub texture_count: usize,
    pub is_alpha8: bool,
    pub thumbnail: Option<StraightRgbaImage>,
}

/// 已打开的 AssetBundle 实例，支持按需解码指定 Texture2D
pub struct OpenedBundle {
    collection: AssetCollection,
    pub metadata: BundleMetadata,
    pub textures: Vec<TextureDescriptor>,
}

impl OpenedBundle {
    pub fn open_path(path: impl AsRef<Path>) -> Result<Self> {
        let path = path.as_ref();
        let file_size = std::fs::metadata(path)?.len();
        let region = Region::from_file(path)?;
        let header_info = inspect_bundle_header(&region);
        let external_containers = if header_info.signature.is_none() {
            load_external_resource_manager_containers(path)
        } else {
            None
        };
        let studio = Studio::open_with_options(path, AssetLoadOptions::default())?;
        Self::from_studio(studio, file_size, header_info, external_containers)
    }

    pub fn open_bytes(name: impl Into<String>, bytes: Arc<[u8]>) -> Result<Self> {
        let file_size = bytes.len() as u64;
        let region = Region::from_bytes(bytes);
        let header_info = inspect_bundle_header(&region);
        let studio = Studio::open_region_with_options(name, region, AssetLoadOptions::default())?;
        Self::from_studio(studio, file_size, header_info, None)
    }

    fn from_studio(
        studio: Studio,
        file_size: u64,
        header_info: BundleHeaderInfo,
        external_containers: Option<(String, HashMap<i64, String>)>,
    ) -> Result<Self> {
        let mut class_counts: HashMap<String, usize> = HashMap::new();
        let mut total_objects = 0usize;
        let mut unity_version = header_info.unity_version.clone();
        let mut target_platform: Option<String> = None;
        let mut tex_entries: Vec<(usize, usize, i64, String, Option<String>)> = Vec::new();

        let collection = studio.into_collection();

        // 扫描所有 SerializedFile：统计资产类型并收集 Texture2D（复用 loader 已解析的跨文件 container 信息）
        for (file_index, loaded) in collection.serialized_files().iter().enumerate() {
            let sf = &loaded.file;
            // 仅把外部 ResourceManager 映射到文件名匹配的目标 SerializedFile，避免多文件 path_id 冲突
            let file_external_containers = external_containers.as_ref().and_then(|(target_name, map)| {
                let loaded_base = loaded.path.rsplit(['/', '\\']).next().unwrap_or(&loaded.path);
                loaded_base.eq_ignore_ascii_case(target_name).then_some(map)
            });
            if unity_version.is_none() && !sf.unity_version.is_stripped() {
                unity_version = Some(sf.unity_version.to_string());
            }
            if target_platform.is_none() && sf.target_platform != 0 {
                target_platform = Some(target_platform_name(sf.target_platform).into_owned());
            }

            for (object_index, info) in sf.objects.iter().enumerate() {
                total_objects += 1;
                // 优先取嵌入的 TypeTree 根节点类型名，缺失时再回退静态 ClassID 表
                let type_tree_name = info
                    .serialized_type_index
                    .and_then(|idx| sf.types.get(idx))
                    .and_then(|st| st.type_tree.as_ref())
                    .and_then(|tt| tt.nodes.first())
                    .map(|n| n.type_name.as_str())
                    .filter(|s| !s.is_empty());
                let cname = match type_tree_name {
                    Some(name) => std::borrow::Cow::Borrowed(name),
                    None => class_id_name(info.class_id),
                };
                if let Some(count) = class_counts.get_mut(cname.as_ref()) {
                    *count += 1;
                } else {
                    class_counts.insert(cname.into_owned(), 1);
                }

                if info.class_id == TEXTURE_2D_CLASS_ID {
                    let meta = collection.object_metadata(file_index, info.path_id);
                    let meta_name = meta
                        .and_then(|m| m.name.as_deref())
                        .unwrap_or_default()
                        .to_owned();
                    let container_path = meta
                        .and_then(|m| m.container.as_deref())
                        .filter(|s| !s.is_empty())
                        .map(str::to_owned)
                        .or_else(|| {
                            file_external_containers.and_then(|m| m.get(&info.path_id).cloned())
                        });
                    tex_entries.push((file_index, object_index, info.path_id, meta_name, container_path));
                }
            }

            // AssetBundle 兜底：若仍有缺失 container 的贴图，补读当前文件内 AssetBundle entry.asset 的直接引用
            let has_missing_in_file = tex_entries
                .iter()
                .any(|e| e.0 == file_index && e.4.is_none());
            if has_missing_in_file {
                let mut direct_containers: HashMap<i64, String> = HashMap::new();
                for (ab_obj_idx, ab_info) in sf.objects.iter().enumerate() {
                    if ab_info.class_id != ASSET_BUNDLE_CLASS_ID {
                        continue;
                    }
                    let Ok(ab_meta) =
                        sf.read_asset_bundle_metadata(ab_obj_idx, ContainerMetadataReadLimits::default())
                    else {
                        continue;
                    };
                    for entry in ab_meta.container {
                        if entry.asset.file_id == 0 && !entry.key.is_empty() {
                            direct_containers
                                .entry(entry.asset.path_id)
                                .or_insert(entry.key);
                        }
                    }
                }
                if !direct_containers.is_empty() {
                    for entry in &mut tex_entries {
                        if entry.0 == file_index && entry.4.is_none() {
                            if let Some(key) = direct_containers.get(&entry.2) {
                                entry.4 = Some(key.clone());
                            }
                        }
                    }
                }
            }
        }

        // 有 container 路径的按字典序在前，其余按 (file_index, path_id) 稳定排序
        tex_entries.sort_by(|a, b| {
            (a.4.is_none(), a.4.as_deref(), a.0, a.2).cmp(&(
                b.4.is_none(),
                b.4.as_deref(),
                b.0,
                b.2,
            ))
        });

        let mut textures = Vec::new();
        let limits = TextureReadLimits::default();
        for (file_index, object_index, path_id, fallback_name, container_path) in tex_entries {
            let sf = &collection.serialized_files()[file_index].file;
            let Ok(tex) = read_texture2d(&collection, sf, object_index, limits) else {
                continue;
            };
            if tex.width == 0 || tex.height == 0 {
                continue;
            }
            let name = if !tex.name.is_empty() {
                tex.name
            } else if !fallback_name.is_empty() {
                fallback_name
            } else {
                format!("Texture2D_{path_id}")
            };
            let format_name = texture_format_name(tex.format.0).into_owned();
            textures.push(TextureDescriptor {
                index: textures.len(),
                file_index,
                object_index,
                path_id,
                name,
                container_path,
                width: tex.width,
                height: tex.height,
                format_name,
                mip_count: tex.mip_count,
            });
        }

        let mut asset_counts: Vec<(String, usize)> = class_counts.into_iter().collect();
        asset_counts.sort_by(|a, b| b.1.cmp(&a.1).then_with(|| a.0.cmp(&b.0)));

        let subfile_count = header_info
            .subfile_count
            .unwrap_or_else(|| collection.serialized_files().len() + collection.resources().len());

        let metadata = BundleMetadata {
            file_size,
            signature: header_info.signature,
            bundle_version: header_info.bundle_version,
            unity_version,
            compression: header_info.compression,
            target_platform,
            subfile_count,
            total_objects,
            asset_counts,
        };

        Ok(Self {
            collection,
            metadata,
            textures,
        })
    }

    /// 解码指定索引的 Texture2D，输出自顶向下直通 RGBA 与预乘 MipChain
    pub fn decode_texture(&self, index: usize) -> Result<DecodedTexture> {
        let desc = self
            .textures
            .get(index)
            .ok_or(AbError::InvalidTextureIndex(index))?;
        let straight = self.decode_texture_straight(desc)?;
        let mip_chain = MipChain::from_straight_rgba(straight.width, straight.height, &straight.rgba);
        Ok(DecodedTexture {
            width: straight.width,
            height: straight.height,
            straight_rgba: straight.rgba,
            mip_chain,
        })
    }

    /// 解码指定索引的 Texture2D 并缩放到 `max_size` 以内（优先使用内建 mipmap 加速，不构建完整 MipChain）
    pub fn decode_texture_thumbnail(&self, index: usize, max_size: u32) -> Result<StraightRgbaImage> {
        let desc = self
            .textures
            .get(index)
            .ok_or(AbError::InvalidTextureIndex(index))?;
        let straight = self.decode_texture_for_thumbnail(desc, max_size)?;
        Ok(resize_fit_straight(
            &straight.rgba,
            straight.width,
            straight.height,
            max_size,
        ))
    }

    /// 解码指定索引的 Texture2D 并缩放到 `max_size` 以内，直接返回预乘 RGBA（供 egui 缩略图使用）
    pub fn decode_texture_thumbnail_premul(
        &self,
        index: usize,
        max_size: u32,
    ) -> Result<PremulRgbaImage> {
        let desc = self
            .textures
            .get(index)
            .ok_or(AbError::InvalidTextureIndex(index))?;
        let straight = self.decode_texture_for_thumbnail(desc, max_size)?;
        Ok(resize_fit_premul(
            &straight.rgba,
            straight.width,
            straight.height,
            max_size,
        ))
    }

    fn decode_texture_straight(&self, desc: &TextureDescriptor) -> Result<StraightRgbaImage> {
        let sf = &self.collection.serialized_files()[desc.file_index].file;
        let limits = TextureReadLimits::default();
        let tex = read_texture2d(&self.collection, sf, desc.object_index, limits)?;
        let base_mip = tex.mips_stripped.min(tex.mip_count.saturating_sub(1));
        let mut rgba = tex.decode_mip_rgba8(base_mip, limits)?;
        // unity-rs-core 解码输出为 Unity 原生自底向上行序，转换为标准自顶向下行序
        flip_vertical_rgba(rgba.width, rgba.height, &mut rgba.pixels);
        Ok(StraightRgbaImage {
            width: rgba.width,
            height: rgba.height,
            rgba: rgba.pixels,
        })
    }

    fn decode_texture_for_thumbnail(
        &self,
        desc: &TextureDescriptor,
        max_size: u32,
    ) -> Result<StraightRgbaImage> {
        let sf = &self.collection.serialized_files()[desc.file_index].file;
        let limits = TextureReadLimits::default();
        let tex = read_texture2d(&self.collection, sf, desc.object_index, limits)?;
        let base_mip = tex.mips_stripped.min(tex.mip_count.saturating_sub(1));
        let chosen_mip = pick_thumbnail_mip(&tex, max_size);
        let mut rgba = match tex.decode_mip_rgba8(chosen_mip, limits) {
            Ok(img) => img,
            // Crunch / Switch swizzle / 多表面或被截断的 mip 仅支持 base_mip，失败时回退
            Err(_) if chosen_mip != base_mip => tex.decode_mip_rgba8(base_mip, limits)?,
            Err(err) => return Err(err.into()),
        };
        flip_vertical_rgba(rgba.width, rgba.height, &mut rgba.pixels);
        Ok(StraightRgbaImage {
            width: rgba.width,
            height: rgba.height,
            rgba: rgba.pixels,
        })
    }
}

/// 对裸 SerializedFile（如 `resources.assets`），尝试从同目录 `globalgamemanagers` / `mainData` 读取 ResourceManager 容器路径
fn load_external_resource_manager_containers(
    target_path: &Path,
) -> Option<(String, HashMap<i64, String>)> {
    let parent = target_path.parent()?;
    let target_name = target_path.file_name().and_then(|n| n.to_str())?;

    for candidate_name in ["globalgamemanagers", "mainData"] {
        if candidate_name.eq_ignore_ascii_case(target_name) {
            continue;
        }
        let candidate = parent.join(candidate_name);
        if !candidate.is_file() {
            continue;
        }
        let Ok(region) = Region::from_file(&candidate) else {
            continue;
        };
        let Ok(sf) = SerializedFile::open(region) else {
            continue;
        };

        let matching_file_ids: HashSet<i32> = sf
            .externals
            .iter()
            .enumerate()
            .filter_map(|(idx, ext)| {
                let ext_base = ext.path.rsplit(['/', '\\']).next().unwrap_or(&ext.path);
                if ext_base.eq_ignore_ascii_case(target_name) {
                    i32::try_from(idx + 1).ok()
                } else {
                    None
                }
            })
            .collect();
        if matching_file_ids.is_empty() {
            continue;
        }

        let mut map = HashMap::new();
        for (obj_idx, info) in sf.objects.iter().enumerate() {
            if info.class_id != RESOURCE_MANAGER_CLASS_ID {
                continue;
            }
            let Ok(rm) = sf
                .read_resource_manager_metadata(obj_idx, ContainerMetadataReadLimits::default())
            else {
                continue;
            };
            for entry in rm.container {
                if matching_file_ids.contains(&entry.asset.file_id) && !entry.key.is_empty() {
                    map.entry(entry.asset.path_id).or_insert(entry.key);
                }
            }
        }
        if !map.is_empty() {
            return Some((target_name.to_owned(), map));
        }
    }

    None
}

struct BundleHeaderInfo {
    signature: Option<String>,
    bundle_version: Option<u32>,
    unity_version: Option<String>,
    compression: Option<String>,
    subfile_count: Option<usize>,
}

fn inspect_bundle_header(region: &Region) -> BundleHeaderInfo {
    let mut cursor = region.cursor();
    let mut reader = EndianReader::new(&mut cursor, unity_rs_core::endian::Endian::Big);
    let Ok(header) = BundleHeader::read(&mut reader) else {
        return BundleHeaderInfo {
            signature: None,
            bundle_version: None,
            unity_version: None,
            compression: None,
            subfile_count: None,
        };
    };

    let mut compression = None;
    let mut subfile_count = None;
    if header.signature == "UnityFS" {
        if let Ok(bundle) = UnityFsBundle::open(region) {
            compression = Some(format!("{:?}", bundle.header.flags.compression()));
            subfile_count = Some(bundle.entries.len());
        }
    }

    let unity_version = if header.unity_revision.is_stripped() {
        if header.unity_version.is_empty() {
            None
        } else {
            Some(header.unity_version)
        }
    } else {
        Some(header.unity_revision.to_string())
    };

    BundleHeaderInfo {
        signature: Some(header.signature),
        bundle_version: Some(header.version),
        unity_version,
        compression,
        subfile_count,
    }
}

/// 快速从文件路径提取缩略图和贴图数量（仅解码第一张有效 Texture2D）
pub fn load_thumbnail_from_path(path: impl AsRef<Path>, max_size: u32) -> Result<ThumbnailProbe> {
    let opened = OpenedBundle::open_path(path)?;
    probe_opened(&opened, max_size)
}

/// 快速从内存字节提取缩略图和贴图数量（仅解码第一张有效 Texture2D）
pub fn load_thumbnail_from_bytes(name: &str, bytes: Arc<[u8]>, max_size: u32) -> Result<ThumbnailProbe> {
    let opened = OpenedBundle::open_bytes(name, bytes)?;
    probe_opened(&opened, max_size)
}

fn probe_opened(opened: &OpenedBundle, max_size: u32) -> Result<ThumbnailProbe> {
    let texture_count = opened.textures.len();
    for i in 0..texture_count {
        if let Ok(thumb) = opened.decode_texture_thumbnail(i, max_size) {
            return Ok(ThumbnailProbe {
                texture_count,
                is_alpha8: opened.textures[i].is_alpha8(),
                thumbnail: Some(thumb),
            });
        }
    }
    Ok(ThumbnailProbe {
        texture_count,
        is_alpha8: false,
        thumbnail: None,
    })
}

/// 挑选长边不小于 `max_size` 的最小可用 mip 层，避免缩略图解码整张 2K/4K 原始贴图
fn pick_thumbnail_mip(tex: &Texture2D, max_size: u32) -> u32 {
    let base = tex.mips_stripped.min(tex.mip_count.saturating_sub(1));
    if max_size == 0 || tex.mip_count <= base + 1 {
        return base;
    }
    let mut best = base;
    for level in (base + 1)..tex.mip_count {
        let Ok((w, h)) = tex.mip_dimensions(level) else {
            break;
        };
        if w.max(h) >= max_size {
            best = level;
        } else {
            break;
        }
    }
    best
}

#[cfg(test)]
mod tests {
    use super::*;
    use unity_rs_core::texture::TextureFormat;

    fn dummy_tex(width: u32, height: u32, mip_count: u32, mips_stripped: u32) -> Texture2D {
        Texture2D {
            path_id: 0,
            name: String::new(),
            width,
            height,
            complete_image_size: 0,
            mips_stripped,
            mip_count,
            format: TextureFormat::RGBA32,
            image_count: 1,
            dimension: 2,
            platform_blob_size: 0,
            platform_blob: None,
            target_platform: 19,
            uses_unity_crunch: false,
            data: Region::from_bytes(Arc::<[u8]>::from(&[][..])),
        }
    }

    #[test]
    fn opened_bundle_is_send_and_sync() {
        fn assert_send_sync<T: Send + Sync>() {}
        assert_send_sync::<OpenedBundle>();
    }

    #[test]
    fn pick_thumbnail_mip_selects_smallest_level_above_target() {
        // 1024x1024: mip 0=1024, 1=512, 2=256, 3=128, 4=64
        let tex = dummy_tex(1024, 1024, 11, 0);
        assert_eq!(pick_thumbnail_mip(&tex, 160), 2);
        assert_eq!(pick_thumbnail_mip(&tex, 128), 3);
        assert_eq!(pick_thumbnail_mip(&tex, 1024), 0);
        assert_eq!(pick_thumbnail_mip(&tex, 0), 0);

        // 单 mip 时始终选 base
        let single = dummy_tex(1024, 1024, 1, 0);
        assert_eq!(pick_thumbnail_mip(&single, 128), 0);

        // 存在 mips_stripped 时不得低于 stripped 边界
        let stripped = dummy_tex(1024, 1024, 11, 3);
        assert_eq!(pick_thumbnail_mip(&stripped, 256), 3);
        assert_eq!(pick_thumbnail_mip(&stripped, 64), 4);

        // 非方形长条图按长边判断：2048x256 -> mip 3 为 256x32 >= 160，mip 4 为 128x16 < 160
        let rect = dummy_tex(2048, 256, 12, 0);
        assert_eq!(pick_thumbnail_mip(&rect, 160), 3);
    }
}
