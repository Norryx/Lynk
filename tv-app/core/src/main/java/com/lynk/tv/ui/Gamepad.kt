package com.lynk.tv.ui

import android.view.InputDevice

private const val SONY = 0x054c

/** A real pad has sticks too; some TVs list a remote service with buttons only. */
private fun gamepad(): InputDevice? = InputDevice.getDeviceIds().asSequence()
    .mapNotNull { InputDevice.getDevice(it) }
    .firstOrNull { !it.isVirtual && it.supportsSource(InputDevice.SOURCE_GAMEPAD) && it.supportsSource(InputDevice.SOURCE_JOYSTICK) }

/** The name of a connected gamepad, or null. */
fun connectedGamepad(): String? = gamepad()?.name

/** Whether the connected gamepad has PlayStation button names. */
fun gamepadIsPlayStation(): Boolean = gamepad()?.vendorId == SONY
