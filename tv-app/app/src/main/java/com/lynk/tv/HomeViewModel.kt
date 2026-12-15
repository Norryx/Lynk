package com.lynk.tv

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.viewModelScope
import com.lynk.tv.host.HostEvent
import com.lynk.tv.host.HostLifecycle
import com.lynk.tv.host.HostSnapshot
import com.lynk.tv.logging.AppLog
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

enum class ExportState { Idle, Working, Failed }

class HomeViewModel(private val container: AppContainer) : ViewModel() {
    private val _host = MutableStateFlow(HostSnapshot.Initial)
    val host: StateFlow<HostSnapshot> = _host.asStateFlow()

    private val _export = MutableStateFlow(ExportState.Idle)
    val export: StateFlow<ExportState> = _export.asStateFlow()

    private val _shareUris = Channel<Uri>(Channel.BUFFERED)
    val shareUris = _shareUris.receiveAsFlow()

    /** Phase 1 has no pairing or polling yet, so the host is Offline until Phase 2 feeds events here. */
    fun onHostEvent(event: HostEvent) {
        _host.value = HostLifecycle.reduce(_host.value, event)
    }

    fun exportDiagnostics() {
        if (_export.value == ExportState.Working) return
        _export.value = ExportState.Working
        viewModelScope.launch {
            try {
                val uri = withContext(Dispatchers.IO) {
                    container.diagnostics.export(container.settings.load(), _host.value)
                }
                _shareUris.send(uri)
                _export.value = ExportState.Idle
            } catch (e: Exception) {
                AppLog.e("diagnostics", "Export failed", e)
                _export.value = ExportState.Failed
            }
        }
    }

    class Factory(private val container: AppContainer) : ViewModelProvider.Factory {
        @Suppress("UNCHECKED_CAST")
        override fun <T : ViewModel> create(modelClass: Class<T>): T = HomeViewModel(container) as T
    }
}
