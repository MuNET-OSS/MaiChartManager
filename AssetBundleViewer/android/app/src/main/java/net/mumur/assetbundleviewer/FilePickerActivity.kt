package net.mumur.assetbundleviewer

import android.content.ActivityNotFoundException
import android.net.Uri
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts

/**
 * 透明中转 Activity，负责唤起系统文档选择器（SAF），支持多选文件并在 finish 前接管 fd。
 */
class FilePickerActivity : ComponentActivity() {
    private val picker =
        registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
            handleResult(uris)
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState == null) {
            try {
                picker.launch(arrayOf("*/*"))
            } catch (_: ActivityNotFoundException) {
                finish()
            } catch (_: Exception) {
                finish()
            }
        }
    }

    private fun handleResult(uris: List<Uri>) {
        if (uris.isNotEmpty()) {
            IncomingFiles.importUrisAsync(this, uris)
        }
        finish()
    }
}
