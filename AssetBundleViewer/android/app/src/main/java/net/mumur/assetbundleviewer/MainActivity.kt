package net.mumur.assetbundleviewer

import android.app.NativeActivity
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import androidx.core.content.IntentCompat

/**
 * 继承 NativeActivity 并拦截 VIEW / SEND / SEND_MULTIPLE Intent，
 * 让 AssetBundleViewer 能直接作为系统「打开方式」使用，且在已启动时支持切换文件。
 */
class MainActivity : NativeActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) {
            handleIncomingIntent(intent)
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleIncomingIntent(intent)
    }

    private fun handleIncomingIntent(intent: Intent?) {
        if (intent == null) {
            return
        }
        val uris = extractUris(intent)
        if (uris.isNotEmpty()) {
            IncomingFiles.importUrisAsync(this, uris)
        }
    }

    private fun extractUris(intent: Intent): List<Uri> {
        return when (intent.action) {
            Intent.ACTION_VIEW -> {
                intent.data?.let(::listOf) ?: emptyList()
            }
            Intent.ACTION_SEND -> {
                val single = IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
                    ?: intent.clipData?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.uri
                single?.let(::listOf) ?: emptyList()
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                val list = IntentCompat.getParcelableArrayListExtra(
                    intent,
                    Intent.EXTRA_STREAM,
                    Uri::class.java,
                )
                if (!list.isNullOrEmpty()) {
                    list
                } else {
                    val clip = intent.clipData
                    if (clip != null && clip.itemCount > 0) {
                        (0 until clip.itemCount).mapNotNull { clip.getItemAt(it).uri }
                    } else {
                        emptyList()
                    }
                }
            }
            else -> emptyList()
        }
    }
}
