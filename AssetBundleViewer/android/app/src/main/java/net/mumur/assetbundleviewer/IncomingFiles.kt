package net.mumur.assetbundleviewer

import android.content.Context
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/**
 * 接收外部 Intent 或文件选择器传来的 URI，后台流式落盘到 cacheDir/incoming/<session>/
 * 并回调 Rust。落盘后即使原 content:// 临时授权过期或被回收，仍可稳定随机读取大文件。
 */
object IncomingFiles {
    data class PendingStream(
        val name: String,
        val pfd: ParcelFileDescriptor,
    )

    private val executor = Executors.newSingleThreadExecutor { runnable ->
        Thread(runnable, "ab-incoming-copy").apply { isDaemon = true }
    }
    private val sessionSeq = AtomicLong(0L)

    init {
        System.loadLibrary("ab_viewer")
    }

    fun importUrisAsync(context: Context, uris: List<Uri>) {
        if (uris.isEmpty()) {
            return
        }
        val appContext = context.applicationContext
        val pending = ArrayList<PendingStream>(uris.size)
        try {
            // 在主线程/当前组件仍持有授权时立即打开 fd 与查询显示名，避免切换后台或 finish 后权限失效
            for (uri in uris) {
                val pfd = appContext.contentResolver.openFileDescriptor(uri, "r")
                    ?: throw IllegalStateException("无法打开文件")
                pending.add(PendingStream(resolveDisplayName(appContext, uri), pfd))
            }
        } catch (error: Exception) {
            for (item in pending) {
                runCatching { item.pfd.close() }
            }
            onImportError(error.message ?: error.javaClass.simpleName)
            return
        }
        importStreamsAsync(appContext, pending)
    }

    fun importStreamsAsync(context: Context, streams: List<PendingStream>) {
        if (streams.isEmpty()) {
            return
        }
        val cacheRoot = File(context.applicationContext.cacheDir, "incoming")
        val sessionId = "${System.currentTimeMillis()}-${sessionSeq.incrementAndGet()}"
        executor.execute {
            try {
                cacheRoot.mkdirs()
                val sessionDir = File(cacheRoot, sessionId)
                if (!sessionDir.mkdirs() && !sessionDir.isDirectory) {
                    throw IllegalStateException("无法创建缓存目录")
                }

                val usedNames = HashSet<String>()
                val paths = ArrayList<String>(streams.size)
                for (item in streams) {
                    val fileName = uniqueFileName(sanitizeName(item.name), usedNames)
                    val target = File(sessionDir, fileName)
                    item.pfd.use { pfd ->
                        FileInputStream(pfd.fileDescriptor).use { input ->
                            FileOutputStream(target).use { output ->
                                input.copyTo(output, bufferSize = 64 * 1024)
                            }
                        }
                    }
                    paths.add(target.absolutePath)
                }

                // 清理上一次会话的旧缓存，避免连续查看大文件撑爆应用存储
                cacheRoot.listFiles()?.forEach { child ->
                    if (child.name != sessionId) {
                        runCatching { child.deleteRecursively() }
                    }
                }
                if (paths.isNotEmpty()) {
                    onFilesReady(paths.toTypedArray())
                }
            } catch (error: Exception) {
                for (item in streams) {
                    runCatching { item.pfd.close() }
                }
                onImportError(error.message ?: error.javaClass.simpleName)
            }
        }
    }

    fun resolveDisplayName(context: Context, uri: Uri): String {
        val queried = runCatching {
            context.contentResolver.query(
                uri,
                arrayOf(OpenableColumns.DISPLAY_NAME),
                null,
                null,
                null,
            )?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    if (idx >= 0 && !cursor.isNull(idx)) cursor.getString(idx) else null
                } else {
                    null
                }
            }
        }.getOrNull()
        val candidate = queried?.takeIf { it.isNotBlank() } ?: uri.lastPathSegment
        return sanitizeName(candidate)
    }

    private fun sanitizeName(raw: String?): String {
        val cleaned = raw
            ?.replace('/', '_')
            ?.replace('\\', '_')
            ?.replace('\u0000', '_')
            ?.trim()
            .orEmpty()
        return if (cleaned.isEmpty() || cleaned == "." || cleaned == "..") "bundle.ab" else cleaned
    }

    private fun uniqueFileName(name: String, usedLower: MutableSet<String>): String {
        if (usedLower.add(name.lowercase())) {
            return name
        }
        val dot = name.lastIndexOf('.')
        val stem = if (dot > 0) name.substring(0, dot) else name
        val ext = if (dot > 0) name.substring(dot) else ""
        var i = 2
        while (true) {
            val candidate = "${stem}_$i$ext"
            if (usedLower.add(candidate.lowercase())) {
                return candidate
            }
            i++
        }
    }

    private external fun onFilesReady(paths: Array<String>)

    private external fun onImportError(message: String)
}
