use std::collections::{BTreeMap, HashMap, HashSet};
use std::io;
use std::path::Path;
use std::sync::Arc;

use unity_rs_core::bundle::{BundleHeader, UnityFsBundle};
use unity_rs_core::endian::EndianReader;
use unity_rs_core::loader::{AssetCollection, AssetLoadOptions};
use unity_rs_core::serialized::ContainerMetadataReadLimits;
use unity_rs_core::source::Region;
use unity_rs_core::studio::Studio;
use unity_rs_core::texture::{TEXTURE_2D_CLASS_ID, TextureReadLimits, read_texture2d};

use crate::class_ids::{class_id_name, target_platform_name, texture_format_name};
use crate::mipmap::{MipChain, StraightRgbaImage, flip_vertical_rgba, resize_fit_straight};

const ASSET_BUNDLE_CLASS_ID: i32 = 142;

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
        let studio = Studio::open_with_options(path, AssetLoadOptions::default())?;
        Self::from_studio(studio, file_size, header_info)
    }

    pub fn open_bytes(name: impl Into<String>, bytes: Arc<[u8]>) -> Result<Self> {
        let file_size = bytes.len() as u64;
        let region = Region::from_bytes(bytes);
        let header_info = inspect_bundle_header(&region);
        let studio = Studio::open_region_with_options(name, region, AssetLoadOptions::default())?;
        Self::from_studio(studio, file_size, header_info)
    }

    fn from_studio(
        studio: Studio,
        file_size: u64,
        header_info: BundleHeaderInfo,
    ) -> Result<Self> {
        let mut class_counts: HashMap<String, usize> = HashMap::new();
        let mut total_objects = 0usize;
        let mut unity_version = header_info.unity_version.clone();
        let mut target_platform: Option<String> = None;
        let mut container_paths: BTreeMap<String, Vec<(usize, i64)>> = BTreeMap::new();
        let mut tex_objects: HashMap<(usize, i64), (usize, String)> = HashMap::new();

        let collection = studio.into_collection();

        // 扫描所有 SerializedFile：统计资产类型、收集 AssetBundle container 与 Texture2D 对象
        for (file_index, loaded) in collection.serialized_files().iter().enumerate() {
            let sf = &loaded.file;
            if unity_version.is_none() && !sf.unity_version.is_stripped() {
                unity_version = Some(sf.unity_version.to_string());
            }
            if target_platform.is_none() && sf.target_platform != 0 {
                target_platform = Some(target_platform_name(sf.target_platform).into_owned());
            }

            for (object_index, info) in sf.objects.iter().enumerate() {
                total_objects += 1;
                let cname = class_id_name(info.class_id).into_owned();
                *class_counts.entry(cname).or_insert(0) += 1;

                if info.class_id == ASSET_BUNDLE_CLASS_ID {
                    if let Ok(ab) = sf.read_asset_bundle_metadata(
                        object_index,
                        ContainerMetadataReadLimits::default(),
                    ) {
                        for entry in ab.container {
                            let target_file = if entry.asset.file_id == 0 {
                                file_index
                            } else {
                                // 外部引用仅在同 bundle 内可匹配时保留
                                file_index
                            };
                            container_paths
                                .entry(entry.key)
                                .or_default()
                                .push((target_file, entry.asset.path_id));
                        }
                    }
                } else if info.class_id == TEXTURE_2D_CLASS_ID {
                    let meta_name = collection
                        .object_metadata(file_index, info.path_id)
                        .and_then(|m| m.name.clone())
                        .unwrap_or_default();
                    tex_objects.insert((file_index, info.path_id), (object_index, meta_name));
                }
            }
        }

        // 先按 container path 字典序收集 Texture2D（与 unity-thumbnailer 顺序保持一致）
        let mut ordered_keys: Vec<((usize, i64), Option<String>)> = Vec::new();
        let mut seen: HashSet<(usize, i64)> = HashSet::new();
        for (cpath, refs) in container_paths {
            for key in refs {
                if tex_objects.contains_key(&key) && seen.insert(key) {
                    ordered_keys.push((key, Some(cpath.clone())));
                }
            }
        }

        // 再补充未出现在 container 中的 Texture2D，按 (file_index, path_id) 稳定排序
        let mut remaining: Vec<(usize, i64)> = tex_objects
            .keys()
            .copied()
            .filter(|k| !seen.contains(k))
            .collect();
        remaining.sort_unstable();
        for key in remaining {
            ordered_keys.push((key, None));
        }

        let mut textures = Vec::new();
        let limits = TextureReadLimits::default();
        for ((file_index, path_id), container_path) in ordered_keys {
            let Some(&(object_index, ref fallback_name)) = tex_objects.get(&(file_index, path_id))
            else {
                continue;
            };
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
                fallback_name.clone()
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

    /// 解码指定索引的 Texture2D 并缩放到 `max_size` 以内（不构建完整 MipChain，适合缩略图）
    pub fn decode_texture_thumbnail(&self, index: usize, max_size: u32) -> Result<StraightRgbaImage> {
        let desc = self
            .textures
            .get(index)
            .ok_or(AbError::InvalidTextureIndex(index))?;
        let straight = self.decode_texture_straight(desc)?;
        Ok(resize_fit_straight(
            &straight.rgba,
            straight.width,
            straight.height,
            max_size,
        ))
    }

    fn decode_texture_straight(&self, desc: &TextureDescriptor) -> Result<StraightRgbaImage> {
        let sf = &self.collection.serialized_files()[desc.file_index].file;
        let tex = read_texture2d(
            &self.collection,
            sf,
            desc.object_index,
            TextureReadLimits::default(),
        )?;
        let mut rgba = tex.decode_mip_rgba8(0, TextureReadLimits::default())?;
        // unity-rs-core 解码输出为 Unity 原生自底向上行序，转换为标准自顶向下行序
        flip_vertical_rgba(rgba.width, rgba.height, &mut rgba.pixels);
        Ok(StraightRgbaImage {
            width: rgba.width,
            height: rgba.height,
            rgba: rgba.pixels,
        })
    }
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
