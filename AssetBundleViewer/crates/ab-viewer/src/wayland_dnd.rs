//! Linux Wayland 原生文件拖放支持。
//! winit 0.30 的 Wayland 后端未实现 `WindowEvent::DroppedFile`，这里复用现有的 `wl_display`
//! 创建独立 `wl_event_queue`，监听 `wl_data_device` 的 `text/uri-list` 拖放事件。

use std::collections::HashMap;
use std::io::Read;
use std::os::fd::AsFd;
use std::path::PathBuf;
use std::thread;

use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui;
use raw_window_handle::{HasDisplayHandle, RawDisplayHandle};
use wayland_client::backend::ObjectId;
use wayland_client::protocol::wl_data_device::{self, WlDataDevice};
use wayland_client::protocol::wl_data_device_manager::{DndAction, WlDataDeviceManager};
use wayland_client::protocol::wl_data_offer::{self, WlDataOffer};
use wayland_client::protocol::wl_registry::{self, WlRegistry};
use wayland_client::protocol::wl_seat::WlSeat;
use wayland_client::{Connection, Dispatch, Proxy, QueueHandle};

const MIME_URI_LIST: &str = "text/uri-list";
const MAX_URI_LIST_BYTES: u64 = 1024 * 1024;

pub enum WaylandDndEvent {
    HoverChanged(bool),
    Dropped(PathBuf),
}

pub fn try_spawn(
    cc: &eframe::CreationContext<'_>,
    ctx: egui::Context,
) -> Option<Receiver<WaylandDndEvent>> {
    let display_handle = HasDisplayHandle::display_handle(cc).ok()?;
    let RawDisplayHandle::Wayland(wl) = display_handle.as_raw() else {
        return None;
    };

    let display_ptr = wl.display.as_ptr() as usize;
    let (tx, rx) = unbounded();

    thread::Builder::new()
        .name("ab-wayland-dnd".into())
        .spawn(move || {
            run_dnd_loop(display_ptr, tx, ctx);
        })
        .ok()?;

    Some(rx)
}

fn run_dnd_loop(display_ptr: usize, tx: Sender<WaylandDndEvent>, ctx: egui::Context) {
    // from_foreign_display 自带独立 wl_event_queue，且 Drop 时不会销毁 winit 持有的 wl_display
    let backend = unsafe {
        wayland_backend::sys::client::Backend::from_foreign_display(display_ptr as *mut _)
    };
    let conn = Connection::from_backend(backend);
    let mut event_queue = conn.new_event_queue();
    let qh = event_queue.handle();

    let mut state = DndState {
        conn: conn.clone(),
        tx,
        ctx,
        ddm: None,
        seats: Vec::new(),
        devices: Vec::new(),
        offer_mimes: HashMap::new(),
        active_dnd: None,
    };

    let _registry = conn.display().get_registry(&qh, ());
    if event_queue.roundtrip(&mut state).is_err() {
        return;
    }

    // 绑定 roundtrip 期间已发现的所有 seat
    state.bind_pending_devices(&qh);
    if conn.flush().is_err() {
        return;
    }

    while event_queue.blocking_dispatch(&mut state).is_ok() {
        state.bind_pending_devices(&qh);
        let _ = conn.flush();
    }
}

struct ActiveDnd {
    offer: WlDataOffer,
    serial: u32,
    accepted: bool,
}

struct DndState {
    conn: Connection,
    tx: Sender<WaylandDndEvent>,
    ctx: egui::Context,
    ddm: Option<WlDataDeviceManager>,
    seats: Vec<(u32, WlSeat)>,
    devices: Vec<WlDataDevice>,
    offer_mimes: HashMap<ObjectId, Vec<String>>,
    active_dnd: Option<ActiveDnd>,
}

impl DndState {
    fn bind_pending_devices(&mut self, qh: &QueueHandle<Self>) {
        let Some(ddm) = self.ddm.as_ref() else {
            return;
        };
        let seats = std::mem::take(&mut self.seats);
        for (_, seat) in seats {
            let dev = ddm.get_data_device(&seat, qh, ());
            self.devices.push(dev);
        }
    }

    fn emit_hover(&self, hovering: bool) {
        let _ = self.tx.send(WaylandDndEvent::HoverChanged(hovering));
        self.ctx.request_repaint();
    }
}

impl Dispatch<WlRegistry, ()> for DndState {
    fn event(
        state: &mut Self,
        registry: &WlRegistry,
        event: wl_registry::Event,
        _: &(),
        _: &Connection,
        qh: &QueueHandle<Self>,
    ) {
        if let wl_registry::Event::Global {
            name,
            interface,
            version,
        } = event
        {
            match interface.as_str() {
                "wl_data_device_manager" if state.ddm.is_none() => {
                    let ddm = registry.bind::<WlDataDeviceManager, _, _>(name, version.min(3), qh, ());
                    state.ddm = Some(ddm);
                }
                "wl_seat" => {
                    let seat = registry.bind::<WlSeat, _, _>(name, 1, qh, ());
                    state.seats.push((name, seat));
                }
                _ => {}
            }
        }
    }
}

impl Dispatch<WlDataDeviceManager, ()> for DndState {
    fn event(
        _: &mut Self,
        _: &WlDataDeviceManager,
        _: wayland_client::protocol::wl_data_device_manager::Event,
        _: &(),
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
    }
}

impl Dispatch<WlSeat, ()> for DndState {
    fn event(
        _: &mut Self,
        _: &WlSeat,
        _: wayland_client::protocol::wl_seat::Event,
        _: &(),
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
    }
}

impl Dispatch<WlDataOffer, ()> for DndState {
    fn event(
        state: &mut Self,
        offer: &WlDataOffer,
        event: wl_data_offer::Event,
        _: &(),
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
        if let wl_data_offer::Event::Offer { mime_type } = event {
            state
                .offer_mimes
                .entry(offer.id())
                .or_default()
                .push(mime_type);
        }
    }
}

impl Dispatch<WlDataDevice, ()> for DndState {
    wayland_client::event_created_child!(DndState, WlDataDevice, [
        wl_data_device::EVT_DATA_OFFER_OPCODE => (WlDataOffer, ()),
    ]);

    fn event(
        state: &mut Self,
        _: &WlDataDevice,
        event: wl_data_device::Event,
        _: &(),
        conn: &Connection,
        _: &QueueHandle<Self>,
    ) {
        match event {
            wl_data_device::Event::DataOffer { id } => {
                state.offer_mimes.entry(id.id()).or_default();
            }
            wl_data_device::Event::Enter {
                serial,
                surface: _,
                x: _,
                y: _,
                id,
            } => {
                let Some(offer) = id else {
                    return;
                };
                let supports_uri = state
                    .offer_mimes
                    .get(&offer.id())
                    .is_some_and(|mimes| mimes.iter().any(|m| m == MIME_URI_LIST));
                if supports_uri {
                    offer.accept(serial, Some(MIME_URI_LIST.to_owned()));
                    if offer.version() >= 3 {
                        offer.set_actions(DndAction::Copy, DndAction::Copy);
                    }
                    let _ = conn.flush();
                    state.active_dnd = Some(ActiveDnd {
                        offer,
                        serial,
                        accepted: true,
                    });
                    state.emit_hover(true);
                } else {
                    offer.accept(serial, None);
                    let _ = conn.flush();
                    state.active_dnd = Some(ActiveDnd {
                        offer,
                        serial,
                        accepted: false,
                    });
                }
            }
            wl_data_device::Event::Motion { .. } => {
                if let Some(dnd) = state.active_dnd.as_ref() {
                    if dnd.accepted {
                        dnd.offer.accept(dnd.serial, Some(MIME_URI_LIST.to_owned()));
                        let _ = conn.flush();
                    }
                }
            }
            wl_data_device::Event::Leave => {
                if let Some(dnd) = state.active_dnd.take() {
                    state.offer_mimes.remove(&dnd.offer.id());
                    dnd.offer.destroy();
                    let _ = conn.flush();
                    if dnd.accepted {
                        state.emit_hover(false);
                    }
                }
            }
            wl_data_device::Event::Drop => {
                let Some(dnd) = state.active_dnd.take() else {
                    return;
                };
                state.offer_mimes.remove(&dnd.offer.id());
                if dnd.accepted {
                    state.emit_hover(false);
                    if let Ok((mut reader, writer)) = std::io::pipe() {
                        dnd.offer.receive(MIME_URI_LIST.to_owned(), writer.as_fd());
                        let _ = conn.flush();
                        // 必须立刻关闭写端，否则读端无法感知源端写入结束（EOF）
                        drop(writer);
                        let tx = state.tx.clone();
                        let ctx = state.ctx.clone();
                        let offer = dnd.offer;
                        let conn = state.conn.clone();
                        thread::spawn(move || {
                            let mut buf = Vec::new();
                            if reader
                                .by_ref()
                                .take(MAX_URI_LIST_BYTES)
                                .read_to_end(&mut buf)
                                .is_ok()
                            {
                                let text = String::from_utf8_lossy(&buf);
                                if let Some(path) = parse_uri_list(&text) {
                                    let _ = tx.send(WaylandDndEvent::Dropped(path));
                                    ctx.request_repaint();
                                }
                            }
                            if offer.version() >= 3 {
                                offer.finish();
                            }
                            offer.destroy();
                            let _ = conn.flush();
                        });
                    } else {
                        dnd.offer.destroy();
                        let _ = conn.flush();
                    }
                } else {
                    dnd.offer.destroy();
                    let _ = conn.flush();
                }
            }
            wl_data_device::Event::Selection { id } => {
                // 不处理剪贴板 selection，及时释放 offer 避免代理对象累积泄漏
                if let Some(offer) = id {
                    state.offer_mimes.remove(&offer.id());
                    offer.destroy();
                }
            }
            _ => {}
        }
    }
}

pub(crate) fn parse_uri_list(text: &str) -> Option<PathBuf> {
    for line in text.lines() {
        let trimmed = line.trim();
        if trimmed.is_empty() || trimmed.starts_with('#') {
            continue;
        }
        let path = ab_core::parse_input_path(std::ffi::OsStr::new(trimmed));
        if !path.as_os_str().is_empty() {
            return Some(path);
        }
    }
    None
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_uri_list_with_comments_and_encoding() {
        let input = "# comment\r\n\r\nfile:///tmp/hello%20world/ui%20jacket.ab\r\nfile:///tmp/second.ab\r\n";
        assert_eq!(
            parse_uri_list(input),
            Some(PathBuf::from("/tmp/hello world/ui jacket.ab"))
        );
    }

    #[test]
    fn empty_uri_list_returns_none() {
        assert_eq!(parse_uri_list("# only comment\n\n  \r\n"), None);
    }
}
