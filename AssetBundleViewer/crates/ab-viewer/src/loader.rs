use std::cmp::Ordering;
use std::collections::{HashSet, VecDeque};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering as AtomicOrdering};
use std::sync::{Arc, Condvar, Mutex};
use std::thread;

use ab_core::{
    BundleMetadata, DecodedTexture, OpenedBundle, PremulRgbaImage, TextureDescriptor,
    load_thumbnail_from_path, resize_fit_premul, straight_to_premul,
};
use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui;

pub const SIDEBAR_THUMB_MAX: u32 = 160;
pub const BOTTOM_THUMB_MAX: u32 = 128;

const SUPPORTED_EXTS: &[&str] = &["ab", "bundle", "unity3d", "assetbundle"];
const BOTTOM_WORKER_COUNT: usize = 3;

/// 判断路径是否是支持的 AssetBundle 扩展名
pub fn is_supported_bundle_path(path: &Path) -> bool {
    path.extension()
        .and_then(|e| e.to_str())
        .is_some_and(|ext| SUPPORTED_EXTS.iter().any(|s| ext.eq_ignore_ascii_case(s)))
}

/// 自然数字比较（让 `ui_jacket_000008.ab` 排在 `ui_jacket_000010.ab` 前）
pub fn natural_cmp(a: &str, b: &str) -> Ordering {
    let mut ai = a.bytes().peekable();
    let mut bi = b.bytes().peekable();
    loop {
        match (ai.peek().copied(), bi.peek().copied()) {
            (None, None) => return Ordering::Equal,
            (None, Some(_)) => return Ordering::Less,
            (Some(_), None) => return Ordering::Greater,
            (Some(ac), Some(bc)) if ac.is_ascii_digit() && bc.is_ascii_digit() => {
                let mut an = 0u64;
                let mut alen = 0usize;
                while let Some(&d) = ai.peek() {
                    if !d.is_ascii_digit() {
                        break;
                    }
                    an = an.saturating_mul(10).saturating_add((d - b'0') as u64);
                    alen += 1;
                    ai.next();
                }
                let mut bn = 0u64;
                let mut blen = 0usize;
                while let Some(&d) = bi.peek() {
                    if !d.is_ascii_digit() {
                        break;
                    }
                    bn = bn.saturating_mul(10).saturating_add((d - b'0') as u64);
                    blen += 1;
                    bi.next();
                }
                match an.cmp(&bn) {
                    Ordering::Equal => match alen.cmp(&blen) {
                        Ordering::Equal => continue,
                        other => return other,
                    },
                    other => return other,
                }
            }
            (Some(ac), Some(bc)) => {
                let al = ac.to_ascii_lowercase();
                let bl = bc.to_ascii_lowercase();
                match al.cmp(&bl) {
                    Ordering::Equal => {
                        ai.next();
                        bi.next();
                    }
                    other => return other,
                }
            }
        }
    }
}

/// 扫描同目录所有支持的 AssetBundle 文件并按自然顺序排列
pub fn scan_sibling_bundles(target: &Path) -> (Vec<PathBuf>, usize) {
    let Some(parent) = target.parent() else {
        return (vec![target.to_path_buf()], 0);
    };
    // 裸相对路径（如 `foo.ab`）的 parent() 为空字符串，需归一化为当前目录
    let dir = if parent.as_os_str().is_empty() {
        Path::new(".")
    } else {
        parent
    };
    let Ok(entries) = std::fs::read_dir(dir) else {
        return (vec![target.to_path_buf()], 0);
    };

    let mut files: Vec<(String, PathBuf)> = entries
        .filter_map(|e| e.ok())
        .map(|e| e.path())
        .filter(|p| p.is_file() && is_supported_bundle_path(p))
        .map(|p| {
            let name = p
                .file_name()
                .map(|n| n.to_string_lossy().into_owned())
                .unwrap_or_default();
            (name, p)
        })
        .collect();

    files.sort_by(|a, b| natural_cmp(&a.0, &b.0).then_with(|| a.1.cmp(&b.1)));

    let target_name = target.file_name();
    let mut current_idx = 0usize;
    let mut found = false;

    // 先仅比较路径与文件名，避免大目录下为每个不匹配项执行 canonicalize
    for (i, (_, p)) in files.iter().enumerate() {
        if p == target || (target_name.is_some() && p.file_name() == target_name) {
            current_idx = i;
            found = true;
            break;
        }
    }

    if !found {
        if let Some(target_canon) = std::fs::canonicalize(target).ok() {
            for (i, (_, p)) in files.iter().enumerate() {
                if std::fs::canonicalize(p).ok().as_ref() == Some(&target_canon) {
                    current_idx = i;
                    found = true;
                    break;
                }
            }
        }
    }

    if !found {
        files.push((
            target
                .file_name()
                .map(|n| n.to_string_lossy().into_owned())
                .unwrap_or_default(),
            target.to_path_buf(),
        ));
        files.sort_by(|a, b| natural_cmp(&a.0, &b.0).then_with(|| a.1.cmp(&b.1)));
        current_idx = files
            .iter()
            .position(|(_, p)| p == target)
            .unwrap_or(0);
    }

    let paths = files.into_iter().map(|(_, p)| p).collect();
    (paths, current_idx)
}

pub enum PrimaryEvent {
    MetaLoaded {
        generation: u64,
        metadata: BundleMetadata,
        textures: Vec<TextureDescriptor>,
    },
    TextureDecoded {
        generation: u64,
        index: usize,
        decoded: DecodedTexture,
    },
    SidebarThumb {
        generation: u64,
        index: usize,
        image: PremulRgbaImage,
    },
    LoadFailed {
        generation: u64,
        error: String,
    },
    TextureDecodeFailed {
        generation: u64,
        index: usize,
        error: String,
    },
}

pub enum BottomEvent {
    Loaded {
        dir_generation: u64,
        index: usize,
        texture_count: usize,
        is_alpha8: bool,
        thumbnail: Option<PremulRgbaImage>,
    },
    Failed {
        dir_generation: u64,
        index: usize,
    },
}

enum PrimaryCmd {
    Open {
        generation: u64,
        path: PathBuf,
    },
    DecodeTexture {
        generation: u64,
        index: usize,
    },
}

struct BottomQueueState {
    dir_generation: u64,
    visible_start: usize,
    visible_end: usize,
    queue: VecDeque<(u64, usize, PathBuf)>,
    in_flight_or_queued: HashSet<(u64, usize)>,
    shutdown: bool,
}

pub struct LoaderHandle {
    primary_tx: Sender<PrimaryCmd>,
    pub primary_rx: Receiver<PrimaryEvent>,
    pub bottom_rx: Receiver<BottomEvent>,
    bottom_shared: Arc<(Mutex<BottomQueueState>, Condvar)>,
    latest_primary_gen: Arc<Mutex<u64>>,
    workers_stop: Arc<AtomicBool>,
}

impl LoaderHandle {
    pub fn spawn(ctx: egui::Context) -> Self {
        let (primary_tx, primary_rx_cmd) = unbounded::<PrimaryCmd>();
        let (primary_ev_tx, primary_ev_rx) = unbounded::<PrimaryEvent>();
        let (bottom_ev_tx, bottom_ev_rx) = unbounded::<BottomEvent>();
        let latest_primary_gen = Arc::new(Mutex::new(0u64));
        let workers_stop = Arc::new(AtomicBool::new(false));

        let bottom_shared = Arc::new((
            Mutex::new(BottomQueueState {
                dir_generation: 0,
                visible_start: 0,
                visible_end: 0,
                queue: VecDeque::new(),
                in_flight_or_queued: HashSet::new(),
                shutdown: false,
            }),
            Condvar::new(),
        ));

        // 高优先级线程：负责当前打开的 AB 解析、主图解码、同 AB 侧边栏缩略图
        {
            let ctx = ctx.clone();
            let latest = latest_primary_gen.clone();
            thread::Builder::new()
                .name("ab-primary".into())
                .spawn(move || {
                    let mut current_gen = 0u64;
                    let mut current_bundle: Option<OpenedBundle> = None;
                    let mut sidebar_pending: VecDeque<usize> = VecDeque::new();

                    loop {
                        // 如果没有待处理的侧边栏缩略图，阻塞等待新命令；否则非阻塞优先响应切换
                        let cmd = if sidebar_pending.is_empty() {
                            match primary_rx_cmd.recv() {
                                Ok(c) => Some(c),
                                Err(_) => break,
                            }
                        } else {
                            match primary_rx_cmd.try_recv() {
                                Ok(c) => Some(c),
                                Err(crossbeam_channel::TryRecvError::Empty) => None,
                                Err(crossbeam_channel::TryRecvError::Disconnected) => break,
                            }
                        };

                        if let Some(cmd) = cmd {
                            match cmd {
                                PrimaryCmd::Open { generation, path } => {
                                    if *latest.lock().unwrap() > generation {
                                        continue;
                                    }
                                    current_gen = generation;
                                    current_bundle = None;
                                    sidebar_pending.clear();

                                    match OpenedBundle::open_path(&path) {
                                        Ok(opened) => {
                                            if *latest.lock().unwrap() != generation {
                                                continue;
                                            }
                                            let tex_count = opened.textures.len();
                                            let _ = primary_ev_tx.send(PrimaryEvent::MetaLoaded {
                                                generation,
                                                metadata: opened.metadata.clone(),
                                                textures: opened.textures.clone(),
                                            });
                                            ctx.request_repaint();

                                            // 优先解码第 0 张主图，立刻呈现给用户
                                            if tex_count > 0 {
                                                match opened.decode_texture(0) {
                                                    Ok(decoded) => {
                                                        if *latest.lock().unwrap() == generation {
                                                            let thumb = resize_fit_premul(
                                                                &decoded.straight_rgba,
                                                                decoded.width,
                                                                decoded.height,
                                                                SIDEBAR_THUMB_MAX,
                                                            );
                                                            if tex_count > 1 {
                                                                let _ = primary_ev_tx.send(
                                                                    PrimaryEvent::SidebarThumb {
                                                                        generation,
                                                                        index: 0,
                                                                        image: thumb,
                                                                    },
                                                                );
                                                            }
                                                            let _ = primary_ev_tx.send(
                                                                PrimaryEvent::TextureDecoded {
                                                                    generation,
                                                                    index: 0,
                                                                    decoded,
                                                                },
                                                            );
                                                            ctx.request_repaint();
                                                        }
                                                    }
                                                    Err(err) => {
                                                        let _ = primary_ev_tx.send(
                                                            PrimaryEvent::TextureDecodeFailed {
                                                                generation,
                                                                index: 0,
                                                                error: err.to_string(),
                                                            },
                                                        );
                                                        ctx.request_repaint();
                                                    }
                                                }
                                                if tex_count > 1 {
                                                    for i in 1..tex_count {
                                                        sidebar_pending.push_back(i);
                                                    }
                                                }
                                            }

                                            current_bundle = Some(opened);
                                        }
                                        Err(err) => {
                                            let _ = primary_ev_tx.send(PrimaryEvent::LoadFailed {
                                                generation,
                                                error: err.to_string(),
                                            });
                                            ctx.request_repaint();
                                        }
                                    }
                                }
                                PrimaryCmd::DecodeTexture { generation, index } => {
                                    if generation != current_gen
                                        || *latest.lock().unwrap() != generation
                                    {
                                        continue;
                                    }
                                    let Some(opened) = current_bundle.as_ref() else {
                                        continue;
                                    };
                                    match opened.decode_texture(index) {
                                        Ok(decoded) => {
                                            if *latest.lock().unwrap() == generation {
                                                let _ = primary_ev_tx.send(
                                                    PrimaryEvent::TextureDecoded {
                                                        generation,
                                                        index,
                                                        decoded,
                                                    },
                                                );
                                                ctx.request_repaint();
                                            }
                                        }
                                        Err(err) => {
                                            let _ = primary_ev_tx.send(
                                                PrimaryEvent::TextureDecodeFailed {
                                                    generation,
                                                    index,
                                                    error: err.to_string(),
                                                },
                                            );
                                            ctx.request_repaint();
                                        }
                                    }
                                }
                            }
                            continue;
                        }

                        // 空闲时顺次解码当前多图 AB 的左侧缩略图
                        if let Some(idx) = sidebar_pending.pop_front() {
                            if *latest.lock().unwrap() != current_gen {
                                sidebar_pending.clear();
                                continue;
                            }
                            if let Some(opened) = current_bundle.as_ref() {
                                if let Ok(thumb) =
                                    opened.decode_texture_thumbnail(idx, SIDEBAR_THUMB_MAX)
                                {
                                    if *latest.lock().unwrap() == current_gen {
                                        let premul = PremulRgbaImage {
                                            width: thumb.width,
                                            height: thumb.height,
                                            rgba: straight_to_premul(&thumb.rgba),
                                        };
                                        let _ = primary_ev_tx.send(PrimaryEvent::SidebarThumb {
                                            generation: current_gen,
                                            index: idx,
                                            image: premul,
                                        });
                                        ctx.request_repaint();
                                    }
                                }
                            }
                        }
                    }
                })
                .expect("spawn ab-primary thread");
        }

        // 低优先级线程池：仅后台加载底部条可见窗口及附近相邻 AB 缩略图
        for worker_id in 0..BOTTOM_WORKER_COUNT {
            let shared = bottom_shared.clone();
            let ev_tx = bottom_ev_tx.clone();
            let ctx = ctx.clone();
            thread::Builder::new()
                .name(format!("ab-thumb-{worker_id}"))
                .spawn(move || {
                    loop {
                        let task = {
                            let (lock, cvar) = &*shared;
                            let mut st = lock.lock().unwrap();
                            loop {
                                if st.shutdown {
                                    return;
                                }
                                if let Some((item_gen, idx, path)) = st.queue.pop_front() {
                                    // 跳过过期目录或已滚出可视缓冲区的任务，避免大目录空耗 IO/CPU
                                    if item_gen != st.dir_generation
                                        || idx < st.visible_start
                                        || idx >= st.visible_end
                                    {
                                        st.in_flight_or_queued.remove(&(item_gen, idx));
                                        continue;
                                    }
                                    break (item_gen, idx, path);
                                }
                                st = cvar.wait(st).unwrap();
                            }
                        };

                        let (item_gen, idx, path) = task;
                        let result = load_thumbnail_from_path(&path, BOTTOM_THUMB_MAX);
                        let (lock, _) = &*shared;
                        let still_current = {
                            let mut st = lock.lock().unwrap();
                            // 任务完成后立即移除去重标记，确保 LRU 淘汰后滚回可见区可重新加载
                            st.in_flight_or_queued.remove(&(item_gen, idx));
                            st.dir_generation == item_gen && !st.shutdown
                        };

                        if still_current {
                            match result {
                                Ok(probe) => {
                                    let thumb = probe.thumbnail.map(|img| PremulRgbaImage {
                                        width: img.width,
                                        height: img.height,
                                        rgba: straight_to_premul(&img.rgba),
                                    });
                                    let _ = ev_tx.send(BottomEvent::Loaded {
                                        dir_generation: item_gen,
                                        index: idx,
                                        texture_count: probe.texture_count,
                                        is_alpha8: probe.is_alpha8,
                                        thumbnail: thumb,
                                    });
                                }
                                Err(_) => {
                                    let _ = ev_tx.send(BottomEvent::Failed {
                                        dir_generation: item_gen,
                                        index: idx,
                                    });
                                }
                            }
                            ctx.request_repaint();
                        }
                    }
                })
                .expect("spawn ab-thumb worker");
        }

        Self {
            primary_tx,
            primary_rx: primary_ev_rx,
            bottom_rx: bottom_ev_rx,
            bottom_shared,
            latest_primary_gen,
            workers_stop,
        }
    }

    pub fn open_bundle(&self, generation: u64, path: PathBuf) {
        *self.latest_primary_gen.lock().unwrap() = generation;
        let _ = self.primary_tx.send(PrimaryCmd::Open { generation, path });
    }

    pub fn request_texture(&self, generation: u64, index: usize) {
        let _ = self
            .primary_tx
            .send(PrimaryCmd::DecodeTexture { generation, index });
    }

    pub fn reset_bottom_dir(&self, dir_generation: u64) {
        let (lock, cvar) = &*self.bottom_shared;
        let mut st = lock.lock().unwrap();
        st.dir_generation = dir_generation;
        st.visible_start = 0;
        st.visible_end = 0;
        st.queue.clear();
        st.in_flight_or_queued.clear();
        cvar.notify_all();
    }

    /// 清理被 LRU 淘汰项可能残留的去重标记，确保重新滚入可见区时能够再次调度
    pub fn forget_bottom_indices(&self, dir_generation: u64, indices: &[usize]) {
        if indices.is_empty() {
            return;
        }
        let (lock, _) = &*self.bottom_shared;
        let mut st = lock.lock().unwrap();
        if st.dir_generation != dir_generation {
            return;
        }
        for &idx in indices {
            st.in_flight_or_queued.remove(&(dir_generation, idx));
        }
    }

    /// 按当前可见窗口 + 预取范围调度底部缩略图加载（优先排近邻项）
    pub fn schedule_bottom_range(
        &self,
        dir_generation: u64,
        visible_start: usize,
        visible_end: usize,
        candidates: impl IntoIterator<Item = (usize, PathBuf)>,
    ) {
        let (lock, cvar) = &*self.bottom_shared;
        let mut st = lock.lock().unwrap();
        if st.dir_generation != dir_generation {
            return;
        }
        st.visible_start = visible_start;
        st.visible_end = visible_end;
        // 清空还未执行的旧队列并重排，保证快速滚动后立即加载眼前可见项
        let pending_old: Vec<(u64, usize)> = st.queue.drain(..).map(|(g, i, _)| (g, i)).collect();
        for key in pending_old {
            st.in_flight_or_queued.remove(&key);
        }
        for (idx, path) in candidates {
            if st.in_flight_or_queued.insert((dir_generation, idx)) {
                st.queue.push_back((dir_generation, idx, path));
            }
        }
        cvar.notify_all();
    }
}

impl Drop for LoaderHandle {
    fn drop(&mut self) {
        self.workers_stop.store(true, AtomicOrdering::Relaxed);
        let (lock, cvar) = &*self.bottom_shared;
        let mut st = lock.lock().unwrap();
        st.shutdown = true;
        cvar.notify_all();
    }
}
