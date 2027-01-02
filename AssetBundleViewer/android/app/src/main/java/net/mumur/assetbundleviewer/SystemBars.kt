package net.mumur.assetbundleviewer

import android.app.Activity
import androidx.core.view.WindowCompat

/**
 * 随应用亮/暗色主题动态切换状态栏与导航栏图标明暗。
 */
object SystemBars {
    @JvmStatic
    fun apply(activity: Activity, darkMode: Boolean) {
        activity.runOnUiThread {
            val window = activity.window ?: return@runOnUiThread
            val controller = WindowCompat.getInsetsController(window, window.decorView)
            controller.isAppearanceLightStatusBars = !darkMode
            controller.isAppearanceLightNavigationBars = !darkMode
        }
    }
}
