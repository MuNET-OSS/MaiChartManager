//! Android 平台适配层：管理 Activity 生命周期、安全区 insets、外部 Intent 文件队列、
//! 系统文件选择器、MediaStore 保存与 FileProvider 分享。

use std::path::PathBuf;
use std::sync::OnceLock;

use crossbeam_channel::{Receiver, Sender, unbounded};
use eframe::egui;
use jni::objects::{JClass, JObject, JObjectArray, JString, JValue};
use winit::platform::android::activity::AndroidApp;

pub enum AndroidEvent {
    OpenFiles(Vec<PathBuf>),
    Error(String),
}

static APP: OnceLock<AndroidApp> = OnceLock::new();
static EGUI_CTX: OnceLock<egui::Context> = OnceLock::new();
static EVENT_CH: OnceLock<(Sender<AndroidEvent>, Receiver<AndroidEvent>)> = OnceLock::new();

fn event_channel() -> &'static (Sender<AndroidEvent>, Receiver<AndroidEvent>) {
    EVENT_CH.get_or_init(unbounded)
}

pub fn init(app: AndroidApp) {
    let _ = APP.set(app);
}

pub fn register_egui_context(ctx: egui::Context) {
    let _ = EGUI_CTX.set(ctx);
}

/// 应用私有的内部数据目录（`/data/user/0/<包名>/files`），Android 进程无 HOME/XDG 环境变量。
pub fn files_dir() -> Option<PathBuf> {
    APP.get()?.internal_data_path()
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
    if let Some(ctx) = EGUI_CTX.get() {
        ctx.request_repaint();
    }
}

/// 读取系统栏与刘海屏在「上 下 左 右」占用的物理像素，窗口尚未挂上时返回 None。
pub fn safe_area() -> Option<[f32; 4]> {
    let app = APP.get()?;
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
    let app = APP
        .get()
        .ok_or_else(|| "Android app not initialized".to_owned())?;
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
