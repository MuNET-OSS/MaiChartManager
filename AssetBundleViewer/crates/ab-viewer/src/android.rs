//! Android 平台适配层：管理 Activity 生命周期、安全区 insets、外部 Intent 文件队列、
//! 系统文件选择器、MediaStore 保存与 FileProvider 分享。

use std::path::PathBuf;
use std::sync::atomic::{AtomicU8, Ordering};
use std::sync::{OnceLock, RwLock};

use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui;
use jni::objects::{JClass, JObject, JObjectArray, JString, JValue};
use winit::platform::android::activity::AndroidApp;

pub enum AndroidEvent {
    OpenFiles(Vec<PathBuf>),
    Error(String),
    BackPressed,
}

static APP: RwLock<Option<AndroidApp>> = RwLock::new(None);
static EGUI_CTX: RwLock<Option<egui::Context>> = RwLock::new(None);
static EVENT_CH: OnceLock<(Sender<AndroidEvent>, Receiver<AndroidEvent>)> = OnceLock::new();
/// 0 = 未知，1 = 亮色，2 = 暗色；由 SystemBars.notifyNightMode 推送或首次 JNI 探测填充
static SYSTEM_NIGHT_MODE: AtomicU8 = AtomicU8::new(0);

fn event_channel() -> &'static (Sender<AndroidEvent>, Receiver<AndroidEvent>) {
    EVENT_CH.get_or_init(unbounded)
}

pub fn init(app: AndroidApp) {
    if let Ok(mut slot) = APP.write() {
        *slot = Some(app);
    }
}

pub fn register_egui_context(ctx: egui::Context) {
    if let Ok(mut slot) = EGUI_CTX.write() {
        *slot = Some(ctx);
    }
}

fn current_app() -> Option<AndroidApp> {
    APP.read().ok()?.clone()
}

fn request_repaint() {
    if let Ok(guard) = EGUI_CTX.read() {
        if let Some(ctx) = guard.as_ref() {
            ctx.request_repaint();
        }
    }
}

/// 应用私有的内部数据目录（`/data/user/0/<包名>/files`），Android 进程无 HOME/XDG 环境变量。
pub fn files_dir() -> Option<PathBuf> {
    current_app()?.internal_data_path()
}

pub fn drain_events() -> Vec<AndroidEvent> {
    let (_, rx) = event_channel();
    let mut out = Vec::new();
    while let Ok(ev) = rx.try_recv() {
        out.push(ev);
    }
    out
}

fn push_event(event: AndroidEvent) {
    let (tx, _) = event_channel();
    let _ = tx.send(event);
    request_repaint();
}

/// 读取系统栏与刘海屏在「上 下 左 右」占用的物理像素，窗口尚未挂上时返回 None。
pub fn safe_area() -> Option<[f32; 4]> {
    let app = current_app()?;
    // SAFETY: 两个指针均来自 android-activity 持有的全局引用，在应用生命周期内有效。
    let vm = unsafe { jni::JavaVM::from_raw(app.vm_as_ptr().cast()) }.ok()?;
    let mut env = vm.attach_current_thread().ok()?;
    let activity = unsafe { JObject::from_raw(app.activity_as_ptr().cast()) };

    let window = env
        .call_method(&activity, "getWindow", "()Landroid/view/Window;", &[])
        .ok()?
        .l()
        .ok()?;
    let decor = env
        .call_method(&window, "getDecorView", "()Landroid/view/View;", &[])
        .ok()?
        .l()
        .ok()?;
    let insets = env
        .call_method(
            &decor,
            "getRootWindowInsets",
            "()Landroid/view/WindowInsets;",
            &[],
        )
        .ok()?
        .l()
        .ok()?;
    if insets.is_null() {
        return None;
    }

    let bars_type = env
        .call_static_method("android/view/WindowInsets$Type", "systemBars", "()I", &[])
        .and_then(|v| v.i());
    let Ok(bars_type) = bars_type else {
        // API 30 以下没有 WindowInsets.Type，清掉异常后回退旧接口。
        let _ = env.exception_clear();
        let top = env
            .call_method(&insets, "getSystemWindowInsetTop", "()I", &[])
            .ok()?
            .i()
            .ok()? as f32;
        let bottom = env
            .call_method(&insets, "getSystemWindowInsetBottom", "()I", &[])
            .ok()?
            .i()
            .ok()? as f32;
        let left = env
            .call_method(&insets, "getSystemWindowInsetLeft", "()I", &[])
            .ok()?
            .i()
            .ok()? as f32;
        let right = env
            .call_method(&insets, "getSystemWindowInsetRight", "()I", &[])
            .ok()?
            .i()
            .ok()? as f32;
        return Some([top, bottom, left, right]);
    };

    let cutout_type = env
        .call_static_method(
            "android/view/WindowInsets$Type",
            "displayCutout",
            "()I",
            &[],
        )
        .and_then(|v| v.i())
        .unwrap_or_else(|_| {
            let _ = env.exception_clear();
            0
        });
    let mask = bars_type | cutout_type;

    let bars = env
        .call_method(
            &insets,
            "getInsets",
            "(I)Landroid/graphics/Insets;",
            &[JValue::Int(mask)],
        )
        .ok()?
        .l()
        .ok()?;
    let top = env.get_field(&bars, "top", "I").ok()?.i().ok()? as f32;
    let bottom = env.get_field(&bars, "bottom", "I").ok()?.i().ok()? as f32;
    let left = env.get_field(&bars, "left", "I").ok()?.i().ok()? as f32;
    let right = env.get_field(&bars, "right", "I").ok()?.i().ok()? as f32;
    Some([top, bottom, left, right])
}

/// 通过 Activity 的 ClassLoader 加载应用类；native 线程默认的 BootClassLoader 看不到应用类。
fn load_app_class<'local>(
    env: &mut jni::JNIEnv<'local>,
    activity: &JObject<'local>,
    full_name: &str,
) -> jni::errors::Result<JClass<'local>> {
    let loader = env
        .call_method(activity, "getClassLoader", "()Ljava/lang/ClassLoader;", &[])?
        .l()?;
    let class_name = env.new_string(full_name)?;
    let class_obj = env
        .call_method(
            &loader,
            "loadClass",
            "(Ljava/lang/String;)Ljava/lang/Class;",
            &[JValue::Object(&class_name)],
        )?
        .l()?;
    Ok(JClass::from(class_obj))
}

fn with_activity<R>(
    f: impl for<'local> FnOnce(&mut jni::JNIEnv<'local>, &JObject<'local>) -> jni::errors::Result<R>,
) -> Result<R, String> {
    let app = current_app().ok_or_else(|| "Android app not initialized".to_owned())?;
    // SAFETY: 两个指针均来自 android-activity 持有的全局引用，在应用生命周期内有效。
    let vm = unsafe { jni::JavaVM::from_raw(app.vm_as_ptr().cast()) }
        .map_err(|e| format!("JVM unavailable: {e}"))?;
    let mut env = vm
        .attach_current_thread()
        .map_err(|e| format!("attach thread failed: {e}"))?;
    let activity = unsafe { JObject::from_raw(app.activity_as_ptr().cast()) };

    match f(&mut env, &activity) {
        Ok(val) => Ok(val),
        Err(err) => {
            // 防止挂起的 Java 异常污染后续 JNI 调用。
            let _ = env.exception_clear();
            Err(err.to_string())
        }
    }
}

/// 读取系统深浅色模式。优先读原子缓存（零 JNI 开销），首次未知时主动通过 Configuration 查询。
pub fn system_is_dark() -> Option<bool> {
    match SYSTEM_NIGHT_MODE.load(Ordering::Relaxed) {
        1 => return Some(false),
        2 => return Some(true),
        _ => {}
    }

    let night = with_activity(|env, activity| {
        let app_ctx = env
            .call_method(
                activity,
                "getApplicationContext",
                "()Landroid/content/Context;",
                &[],
            )?
            .l()?;
        let res = env
            .call_method(
                &app_ctx,
                "getResources",
                "()Landroid/content/res/Resources;",
                &[],
            )?
            .l()?;
        let config = env
            .call_method(
                &res,
                "getConfiguration",
                "()Landroid/content/res/Configuration;",
                &[],
            )?
            .l()?;
        let ui_mode = env.get_field(&config, "uiMode", "I")?.i()?;
        const UI_MODE_NIGHT_MASK: i32 = 0x30;
        const UI_MODE_NIGHT_NO: i32 = 0x10;
        const UI_MODE_NIGHT_YES: i32 = 0x20;
        Ok(match ui_mode & UI_MODE_NIGHT_MASK {
            UI_MODE_NIGHT_YES => Some(true),
            UI_MODE_NIGHT_NO => Some(false),
            _ => None,
        })
    })
    .ok()
    .flatten();

    if let Some(is_dark) = night {
        SYSTEM_NIGHT_MODE.store(if is_dark { 2 } else { 1 }, Ordering::Relaxed);
    }
    night
}

/// 同步状态栏与导航栏图标明暗。
pub fn apply_system_bars(dark_mode: bool) {
    let _ = with_activity(|env, activity| {
        let cls = load_app_class(env, activity, "net.mumur.assetbundleviewer.SystemBars")?;
        env.call_static_method(
            cls,
            "apply",
            "(Landroid/app/Activity;Z)V",
            &[
                JValue::Object(activity),
                JValue::Bool(u8::from(dark_mode)),
            ],
        )?;
        Ok(())
    });
}

/// 退回后台（独立任务）或结束当前 Activity 返回调用方（被外部打开方式拉起时）。
pub fn exit_or_move_to_back() {
    let _ = with_activity(|env, activity| {
        let cls = load_app_class(env, activity, "net.mumur.assetbundleviewer.SystemBars")?;
        env.call_static_method(
            cls,
            "exitOrMoveToBack",
            "(Landroid/app/Activity;)V",
            &[JValue::Object(activity)],
        )?;
        Ok(())
    });
}

/// 唤起透明中转 Activity 打开系统文档选择器。
pub fn launch_file_picker() -> Result<(), String> {
    with_activity(|env, activity| {
        let intent = env.new_object("android/content/Intent", "()V", &[])?;
        let pkg = env.new_string("net.mumur.assetbundleviewer")?;
        let cls = env.new_string("net.mumur.assetbundleviewer.FilePickerActivity")?;
        env.call_method(
            &intent,
            "setClassName",
            "(Ljava/lang/String;Ljava/lang/String;)Landroid/content/Intent;",
            &[JValue::Object(&pkg), JValue::Object(&cls)],
        )?;
        env.call_method(
            activity,
            "startActivity",
            "(Landroid/content/Intent;)V",
            &[JValue::Object(&intent)],
        )?;
        Ok(())
    })
}

/// 将 PNG 字节写入系统相册（API 29+ 走 MediaStore，旧版退回应用外部 Pictures 目录）。
pub fn save_png_to_gallery(
    file_name: &str,
    subfolder: Option<&str>,
    png_bytes: &[u8],
) -> Result<(), String> {
    let err_opt = with_activity(|env, activity| {
        let cls = load_app_class(env, activity, "net.mumur.assetbundleviewer.MediaExporter")?;
        let j_name = env.new_string(file_name)?;
        let j_sub: JObject<'_> = match subfolder {
            Some(s) if !s.is_empty() => env.new_string(s)?.into(),
            _ => JObject::null(),
        };
        let j_bytes = env.byte_array_from_slice(png_bytes)?;
        let ret = env
            .call_static_method(
                cls,
                "savePng",
                "(Landroid/app/Activity;Ljava/lang/String;Ljava/lang/String;[B)Ljava/lang/String;",
                &[
                    JValue::Object(activity),
                    JValue::Object(&j_name),
                    JValue::Object(&j_sub),
                    JValue::Object(&j_bytes),
                ],
            )?
            .l()?;
        if ret.is_null() {
            Ok(None)
        } else {
            let msg = env.get_string(&JString::from(ret)).map(String::from)?;
            Ok(Some(msg))
        }
    })?;

    match err_opt {
        None => Ok(()),
        Some(msg) => Err(msg),
    }
}

/// 写入缓存并通过 FileProvider 调起系统分享面板发送 PNG。
pub fn share_png(file_name: &str, png_bytes: &[u8]) -> Result<(), String> {
    let err_opt = with_activity(|env, activity| {
        let cls = load_app_class(env, activity, "net.mumur.assetbundleviewer.MediaExporter")?;
        let j_name = env.new_string(file_name)?;
        let j_bytes = env.byte_array_from_slice(png_bytes)?;
        let ret = env
            .call_static_method(
                cls,
                "sharePng",
                "(Landroid/app/Activity;Ljava/lang/String;[B)Ljava/lang/String;",
                &[
                    JValue::Object(activity),
                    JValue::Object(&j_name),
                    JValue::Object(&j_bytes),
                ],
            )?
            .l()?;
        if ret.is_null() {
            Ok(None)
        } else {
            let msg = env.get_string(&JString::from(ret)).map(String::from)?;
            Ok(Some(msg))
        }
    })?;

    match err_opt {
        None => Ok(()),
        Some(msg) => Err(msg),
    }
}

/// 接收 Kotlin 推送的系统深浅色变化。
#[unsafe(no_mangle)]
pub extern "system" fn Java_net_mumur_assetbundleviewer_SystemBars_onNightModeChanged(
    _env: jni::JNIEnv<'_>,
    _class: JClass<'_>,
    is_dark: jni::sys::jboolean,
) {
    let next = if is_dark != 0 { 2 } else { 1 };
    let prev = SYSTEM_NIGHT_MODE.swap(next, Ordering::Relaxed);
    if prev != next {
        request_repaint();
    }
}

/// 接收 Android 13+ 预测性返回回调并交由 UI 层分层消费。
#[unsafe(no_mangle)]
pub extern "system" fn Java_net_mumur_assetbundleviewer_SystemBars_onBackPressed(
    _env: jni::JNIEnv<'_>,
    _class: JClass<'_>,
) {
    push_event(AndroidEvent::BackPressed);
}

/// 接收 Kotlin 后台线程落盘完成后的本地缓存文件路径列表。
#[unsafe(no_mangle)]
pub extern "system" fn Java_net_mumur_assetbundleviewer_IncomingFiles_onFilesReady(
    mut env: jni::JNIEnv<'_>,
    _class: JClass<'_>,
    paths: JObjectArray<'_>,
) {
    let len = match env.get_array_length(&paths) {
        Ok(n) => n,
        Err(_) => {
            let _ = env.exception_clear();
            return;
        }
    };
    let mut out = Vec::with_capacity(len.max(0) as usize);
    for i in 0..len {
        let obj = match env.get_object_array_element(&paths, i) {
            Ok(o) => o,
            Err(_) => {
                let _ = env.exception_clear();
                continue;
            }
        };
        if obj.is_null() {
            continue;
        }
        match env.get_string(&JString::from(obj)) {
            Ok(s) => out.push(PathBuf::from(String::from(s))),
            Err(_) => {
                let _ = env.exception_clear();
            }
        }
    }
    if !out.is_empty() {
        push_event(AndroidEvent::OpenFiles(out));
    }
}

/// 接收 Kotlin 导入外部文件时的错误消息。
#[unsafe(no_mangle)]
pub extern "system" fn Java_net_mumur_assetbundleviewer_IncomingFiles_onImportError(
    mut env: jni::JNIEnv<'_>,
    _class: JClass<'_>,
    message: JString<'_>,
) {
    if message.is_null() {
        return;
    }
    let text = match env.get_string(&message) {
        Ok(s) => String::from(s),
        Err(_) => {
            let _ = env.exception_clear();
            "Failed to open incoming file".to_owned()
        }
    };
    push_event(AndroidEvent::Error(text));
}
