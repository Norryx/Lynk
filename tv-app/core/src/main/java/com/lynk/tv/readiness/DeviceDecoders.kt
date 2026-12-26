package com.lynk.tv.readiness

import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.os.Build

/** The video decoders Android lists on this device. */
fun deviceDecoders(): List<DecoderCandidate> =
    MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filterNot { it.isEncoder }.flatMap { info ->
        info.supportedTypes.filter { it.equals("video/hevc", true) || it.equals("video/avc", true) }.map { mime ->
            val video = info.getCapabilitiesForType(mime).videoCapabilities
            DecoderCandidate(mime, isHardware(info), video?.areSizeAndRateSupported(1920, 1080, 60.0) == true)
        }
    }

private fun isHardware(info: MediaCodecInfo): Boolean =
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
        info.isHardwareAccelerated
    } else {
        val name = info.name.lowercase()
        !name.startsWith("omx.google.") && !name.startsWith("c2.android.")
    }
