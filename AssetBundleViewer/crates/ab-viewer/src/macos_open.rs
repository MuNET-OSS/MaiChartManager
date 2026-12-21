//! macOS Finder 文件打开事件桥接（`application:openURLs:`）。
//!
//! macOS 通过 Finder 双击、「打开方式」或拖到 Dock 图标打开 `.ab` 等文件时，
//! `NSApplication` 在 `finishLaunching` 期间会接管 `kAEOpenDocuments` 并回调
//! `[NSApp delegate]` 的 `application:openURLs:`。由于 `winit` 的 `ApplicationDelegate`
//! 未实现该选择器，AppKit 会回退到 `NSDocumentController` 并弹出「无法打开该格式文稿」错误。
//!
//! 本模块在 `eframe::run_native` 之前监听 `NSApplicationWillFinishLaunchingNotification`，
//! 此时 `winit` 已安装好 delegate 且冷启动 `kAEOpenDocuments` 尚未派发；在回调中通过
//! `class_addMethod` 为该 delegate 类注入 `application:openURLs:`，从而同时接管冷启动与运行期打开。
//!
//! 注意：此方案依赖 `winit` 在 `NSApplicationWillFinishLaunchingNotification` 触发前已将
//! `NSApp.delegate` 设置为自身的 `ApplicationDelegate`。未来升级 `eframe` / `winit` 时，
//! 若其改变 delegate 设置时机或不再使用 `NSApp.delegate`，注入可能静默失效，需回归验证
//! Finder 双击打开 `.ab` 文件（冷启动与热启动）。

use std::path::PathBuf;
use std::sync::{Mutex, OnceLock};

use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui;
use objc2::ffi::{class_addMethod, object_getClass};
use objc2::rc::Retained;
use objc2::runtime::{AnyObject, Imp, NSObject, Sel};
use objc2::{MainThreadMarker, MainThreadOnly, class, define_class, msg_send, sel};
use objc2_foundation::{
    NSArray, NSNotification, NSNotificationCenter, NSObjectProtocol, NSString, NSURL,
};

struct BridgeState {
    tx: Sender<PathBuf>,
    egui_ctx: Mutex<Option<egui::Context>>,
}

static BRIDGE: OnceLock<BridgeState> = OnceLock::new();

unsafe extern "C" fn application_open_urls(
    _this: *mut AnyObject,
    _cmd: Sel,
    _application: *mut AnyObject,
    urls_ptr: *mut AnyObject,
) {
    if urls_ptr.is_null() {
        return;
    }
    // 防止 panic 跨 Objective-C `extern "C"` FFI 边界 unwind 导致进程直接 abort
    if let Err(payload) = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        let urls: &NSArray<NSURL> = unsafe { &*(urls_ptr as *const NSArray<NSURL>) };
        let count = urls.count();
        if count == 0 {
            return;
        }
        let Some(state) = BRIDGE.get() else {
            return;
        };
        let mut sent_any = false;
        for i in 0..count {
            let url = urls.objectAtIndex(i);
            if !url.isFileURL() {
                continue;
            }
            if let Some(ns_path) = url.path() {
                let _ = state.tx.send(PathBuf::from(ns_path.to_string()));
                sent_any = true;
            }
        }
        if sent_any {
            if let Ok(guard) = state.egui_ctx.lock() {
                if let Some(ctx) = guard.as_ref() {
                    ctx.request_repaint();
                }
            }
        }
    })) {
        use std::io::Write;
        let msg = payload
            .downcast_ref::<&str>()
            .copied()
            .or_else(|| payload.downcast_ref::<String>().map(String::as_str))
            .unwrap_or("unknown panic");
        let _ = writeln!(
            std::io::stderr(),
            "ab-viewer: application:openURLs: panicked: {msg}"
        );
    }
}

fn attach_open_urls_to_app_delegate() {
    unsafe {
        let app: *mut AnyObject = msg_send![class!(NSApplication), sharedApplication];
        if app.is_null() {
            return;
        }
        // 依赖 winit 在 WillFinishLaunching 前已设置 NSApp.delegate；升级 eframe/winit 时需回归验证 Finder 双击打开。
        let delegate: *mut AnyObject = msg_send![app, delegate];
        if delegate.is_null() {
            return;
        }
        let cls = object_getClass(delegate.cast());
        if cls.is_null() {
            return;
        }
        let imp: Imp = std::mem::transmute::<
            unsafe extern "C" fn(*mut AnyObject, Sel, *mut AnyObject, *mut AnyObject),
            Imp,
        >(application_open_urls);
        // "v@:@@" = void return, self (id), _cmd (SEL), NSApplication* (id), NSArray<NSURL*>* (id)
        let _ = class_addMethod(
            cls as *mut _,
            sel!(application:openURLs:),
            imp,
            c"v@:@@".as_ptr(),
        );
    }
}

define_class!(
    #[unsafe(super(NSObject))]
    #[thread_kind = MainThreadOnly]
    #[name = "AbViewerLaunchObserver"]
    struct LaunchObserver;

    unsafe impl NSObjectProtocol for LaunchObserver {}

    impl LaunchObserver {
        #[unsafe(method(handleWillFinishLaunching:))]
        fn handle_will_finish_launching(&self, _notification: &NSNotification) {
            attach_open_urls_to_app_delegate();
        }
    }
);

impl LaunchObserver {
    fn new(mtm: MainThreadMarker) -> Retained<Self> {
        let this = Self::alloc(mtm).set_ivars(());
        unsafe { msg_send![super(this), init] }
    }
}

unsafe fn register_will_finish_launching_observer(observer: &AnyObject) {
    let center = NSNotificationCenter::defaultCenter();
    let notif_name = NSString::from_str("NSApplicationWillFinishLaunchingNotification");
    unsafe {
        let _: () = msg_send![
            &*center,
            addObserver: observer,
            selector: sel!(handleWillFinishLaunching:),
            name: &*notif_name,
            object: None::<&AnyObject>,
        ];
    }
}

/// 在主线程注册 `NSApplicationWillFinishLaunchingNotification` 观察者，返回接收打开路径的通道。
/// 应在 `eframe::run_native` 之前调用，以接住冷启动与运行期的 Finder 打开事件。
pub fn install_open_documents_handler() -> Option<Receiver<PathBuf>> {
    let mtm = MainThreadMarker::new()?;
    let (tx, rx) = unbounded();
    if BRIDGE
        .set(BridgeState {
            tx,
            egui_ctx: Mutex::new(None),
        })
        .is_err()
    {
        return None;
    }

    let observer = LaunchObserver::new(mtm);
    unsafe {
        register_will_finish_launching_observer(&observer);
    }
    // 进程生命周期内常驻保活观察者对象
    std::mem::forget(observer);

    Some(rx)
}

/// 绑定 `egui::Context`，以便后续通过 Finder 打开文件时立即唤醒界面重绘。
pub fn register_egui_context(ctx: egui::Context) {
    // 兜底：若 `WillFinishLaunching` 早于注册触发，此处再确保注入一次
    attach_open_urls_to_app_delegate();
    if let Some(state) = BRIDGE.get() {
        if let Ok(mut guard) = state.egui_ctx.lock() {
            *guard = Some(ctx);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn register_observer_uses_objc_object_nil_without_debug_panic() {
        // 在 debug 构建下验证 objc2 0.6.5 对 addObserver:selector:name:object: 的参数类型编码校验
        let dummy = NSObject::new();
        let center = NSNotificationCenter::defaultCenter();
        unsafe {
            register_will_finish_launching_observer(&dummy);
            let _: () = msg_send![&*center, removeObserver: &*dummy];
        }
    }
}
