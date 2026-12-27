<p align="center">
  <img src="assets/logo.png" alt="Lynk logo" width="120">
</p>

# Lynk

Play your PC games on an Android TV, phone or tablet at home. Pick a game on the couch and Lynk starts it on the PC and streams it to you. No account and no cloud: everything stays on your home network.

[Česky](README.cs.md) | [Download](https://github.com/Norryx/Lynk/releases/latest)

![Lynk on Windows](assets/pc-devices.png)

<img src="assets/phone-games.png" alt="Game library on a phone" width="260"> <img src="assets/phone-quality.png" alt="Picture quality on a phone" width="260">

## What you need

- A PC with 64-bit Windows 10 (version 2004) or newer and an NVIDIA, AMD or Intel graphics card
- An Android TV / Google TV, phone or tablet with Android 7 or newer
- Both on the same home network: a cable or 5 GHz Wi-Fi is best
- A gamepad. Phones and tablets also have on-screen controls.

## Download

From the [latest release](https://github.com/Norryx/Lynk/releases/latest):

| File | For |
| --- | --- |
| `Lynk-x.y.z-win-x64.msi` | **Windows installer. Start here;** it also contains both Android apps. |
| `Lynk-x.y.z-win-x64.zip` | Windows without installing: unpack it and run `Lynk.exe` |
| `Lynk-x.y.z-tv.apk` | Android TV and Google TV, to install by hand |
| `Lynk-x.y.z-phone.apk` | Android phones and tablets, to install by hand |
| `Lynk-x.y.z-source.zip` | Source code |
| `SHA256SUMS.txt` | Checksums of the files above |

## Install

### 1. On the PC

1. Run the `.msi`. It is not code-signed yet, so Windows may warn you: choose **More info**, then **Run anyway**.
2. Open **Lynk** from the Start menu.
3. Lynk opens on **Setup**. Follow its three steps: turn on streaming, connect a device and pick your options. Windows asks for administrator approval twice.

With the `.zip`, allow Lynk on **private networks** if Windows Firewall asks.

### 2. On the TV, phone or tablet

**From the PC (easiest):** in Lynk open **Devices**, choose **Add device** and follow the steps shown there. You turn on wireless debugging on the device, type in its address and code, and Lynk installs the right app. Turn debugging off again afterwards.

**By hand:** download the APK for your device, open it there and allow installing from that source.

### 3. Pair and play

1. Open Lynk on the device and choose your PC.
2. Compare the code on both screens and approve it on the PC only if it is the same.
3. Pick a game. If one is missing, add it on the PC under **Game library**. You can also start **Steam Big Picture** and the **Windows desktop**, where a gamepad controls the mouse with its left stick or touchpad.

One device can stream at a time.

## Tips

- **Uneven picture:** start with 1080p, 60 FPS and 20 Mbps in **Picture quality**, then raise one thing at a time.
- **Phone with black bars:** on the PC open **Devices** and choose **Allow this size** next to the phone, then select the phone's own size in **Picture quality**.
- **PC not found:** check that both are on the same network, that Windows treats it as **private**, and that no VPN blocks local devices. You can also type the PC's address.
- **Waking the PC:** turn on **Start Lynk when Windows starts**, and Wake-on-LAN in the BIOS if needed.
- **Updating:** install the new `.msi` over the old one, then update the devices with **Add device**.

Lynk is an early version, tested on a small number of devices. When [reporting a problem](https://github.com/Norryx/Lynk/issues), include your device model. **Export diagnostics** in the PC app helps too, but read the file before you share it.

## Privacy and security

The PC accepts connections from the home network only, and only paired devices can control it. Do not forward Lynk's ports to the internet.

## Development

`pc-app/` is the Windows app (.NET 10, WPF), `tv-app/` holds the Android apps (Kotlin, Compose). How to build and package them: [pc-app](pc-app/README.md), [tv-app](tv-app/README.md). The two talk through [host-api.openapi.yaml](host-api.openapi.yaml).

## License and credits

Lynk is licensed under [GPL-3.0](LICENSE). It builds on:

- [Moonlight Android](https://github.com/moonlight-stream/moonlight-android) (GPL-3.0), included in the Android apps with small changes
- [Sunshine](https://github.com/SunshineStream/Sunshine) (GPL-3.0), [ViGEmBus](https://github.com/nefarius/ViGEmBus) (BSD-3-Clause) and [Virtual Display Driver](https://github.com/VirtualDrivers/Virtual-Display-Driver) (MIT), downloaded from their authors during setup

Lynk is not affiliated with these projects.
