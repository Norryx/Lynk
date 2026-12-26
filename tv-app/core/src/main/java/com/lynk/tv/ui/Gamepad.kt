package com.lynk.tv.ui

import android.view.InputDevice

/** The name of a connected gamepad, or null. A real pad has sticks too; some TVs list a remote service with buttons only. */
fun connectedGamepad(): String? = InputDevice.getDeviceIds().asSequence()
    .mapNotNull { InputDevice.getDevice(it) }
    .firstOrNull { !it.isVirtual && it.supportsSource(InputDevice.SOURCE_GAMEPAD) && it.supportsSource(InputDevice.SOURCE_JOYSTICK) }
    ?.name
