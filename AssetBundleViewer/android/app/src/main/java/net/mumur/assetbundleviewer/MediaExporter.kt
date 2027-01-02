package net.mumur.assetbundleviewer

import android.app.Activity
import android.content.ClipData
import android.content.ContentValues
import android.content.Intent
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import androidx.core.content.FileProvider
import java.io.File

/**
 * 处理 Android 侧 PNG 保存到相册与通过 FileProvider 调起系统分享。
 * 方法返回 null 表示成功，非空字符串为错误信息。
 */
object MediaExporter {
    @JvmStatic
    fun savePng(
        activity: Activity,
        fileName: String,
        subfolder: String?,
        bytes: ByteArray,
    ): String? {
        return try {
            val safeName = sanitizeSegment(fileName, "texture.png")
            val safeSub = subfolder?.takeIf { it.isNotBlank() }?.let { sanitizeSegment(it, "bundle") }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                val relPath = if (safeSub != null) {
                    "Pictures/AssetBundleViewer/$safeSub"
                } else {
                    "Pictures/AssetBundleViewer"
                }
                val values = ContentValues().apply {
                    put(MediaStore.Images.Media.DISPLAY_NAME, safeName)
                    put(MediaStore.Images.Media.MIME_TYPE, "image/png")
                    put(MediaStore.Images.Media.RELATIVE_PATH, relPath)
                    put(MediaStore.Images.Media.IS_PENDING, 1)
                }
                val resolver = activity.contentResolver
                val uri = resolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values)
                    ?: return "MediaStore returned null URI"
                try {
                    val out = resolver.openOutputStream(uri)
                        ?: throw IllegalStateException("Cannot open MediaStore output stream")
                    out.use { it.write(bytes) }
                    val publish = ContentValues().apply {
                        put(MediaStore.Images.Media.IS_PENDING, 0)
                    }
                    resolver.update(uri, publish, null, null)
                } catch (error: Exception) {
                    runCatching { resolver.delete(uri, null, null) }
                    throw error
                }
            } else {
                val baseDir = activity.getExternalFilesDir(Environment.DIRECTORY_PICTURES)
                    ?: return "External pictures directory unavailable"
                val targetDir = if (safeSub != null) {
                    File(baseDir, "AssetBundleViewer/$safeSub")
                } else {
                    File(baseDir, "AssetBundleViewer")
                }
                targetDir.mkdirs()
                File(targetDir, safeName).writeBytes(bytes)
            }
            null
        } catch (error: Exception) {
            error.message ?: error.javaClass.simpleName
        }
    }

    @JvmStatic
    fun sharePng(activity: Activity, fileName: String, bytes: ByteArray): String? {
        return try {
            val safeName = sanitizeSegment(fileName, "texture.png")
            val shareDir = File(activity.cacheDir, "share")
            if (shareDir.exists()) {
                shareDir.listFiles()?.forEach { runCatching { it.delete() } }
            } else {
                shareDir.mkdirs()
            }
            val file = File(shareDir, safeName)
            file.writeBytes(bytes)

            val uri = FileProvider.getUriForFile(
                activity,
                "${activity.packageName}.fileprovider",
                file,
            )
            val sendIntent = Intent(Intent.ACTION_SEND).apply {
                type = "image/png"
                putExtra(Intent.EXTRA_STREAM, uri)
                clipData = ClipData.newRawUri(safeName, uri)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            val chooser = Intent.createChooser(sendIntent, null)
            activity.runOnUiThread {
                runCatching { activity.startActivity(chooser) }
            }
            null
        } catch (error: Exception) {
            error.message ?: error.javaClass.simpleName
        }
    }

    private fun sanitizeSegment(raw: String, fallback: String): String {
        val cleaned = raw
            .replace('/', '_')
            .replace('\\', '_')
            .replace(':', '_')
            .replace('\u0000', '_')
            .trim()
        return if (cleaned.isEmpty() || cleaned == "." || cleaned == "..") fallback else cleaned
    }
}
