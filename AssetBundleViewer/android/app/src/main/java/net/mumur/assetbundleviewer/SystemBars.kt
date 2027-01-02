package net.mumur.assetbundleviewer

import android.app.Activity
import android.content.res.Configuration
import androidx.core.view.WindowCompat

/**
 * 随应用亮/暗色主题动态切换状态栏与导航栏图标明暗，并向 Rust 同步系统深浅色与返回事件。
 */
object SystemBars {
    init {
        System.loadLibrary("ab_viewer")
    }

    @JvmStatic
    fun apply(activity: Activity, darkMode: Boolean) {
        activity.runOnUiThread {
            val window = activity.window ?: return@runOnUiThread
            val controller = WindowCompat.getInsetsController(window, window.decorView)
            controller.isAppearanceLightStatusBars = !darkMode
            controller.isAppearanceLightNavigationBars = !darkMode
        }
    }

    @JvmStatic
    fun exitOrMoveToBack(activity: Activity) {
        activity.runOnUiThread {
            if (activity.isTaskRoot) {
                // 独立任务（如从桌面图标启动）：退回后台保留 Activity 与 winit EventLoop，避免再次启动白屏
                activity.moveTaskToBack(true)
            } else {
                // 嵌入在文件管理器等调用方 Task 栈顶：finish 返回调用方，onDestroy 中结束进程以清空 winit 全局状态
                activity.finish()
            }
        }
    }

    fun notifyNightMode(config: Configuration) {
        val isDark = (config.uiMode and Configuration.UI_MODE_NIGHT_MASK) ==
            Configuration.UI_MODE_NIGHT_YES
        onNightModeChanged(isDark)
    }

    fun dispatchBackPressed() {
        onBackPressed()
    }

    private external fun onNightModeChanged(isDark: Boolean)

    private external fun onBackPressed()
}
