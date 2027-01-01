# HM30 Viewer

[Download the latest Windows x64 release](https://github.com/ResizeValue/HM30-Viewer/releases/latest) · [Version history](https://github.com/ResizeValue/HM30-Viewer/releases)

View a SIYI camera over Wi-Fi or Ethernet. Extract the release ZIP and open **HM30 Viewer.exe**, or download **HM30-Viewer-win-x64.exe** directly. An internet connection is optional for viewing.

Independent Windows x64 RTSP viewer for Windows 10 version 1803 or newer with .NET Framework 4.7.2 or later, or Windows 11. No installer, online account or separate media player required. Windows administrator approval is needed only for temporary network changes. The app caches its embedded FFmpeg executable under %LOCALAPPDATA%\HM30 Viewer and saves PNG captures in Pictures\HM30.

## Automatic updates

Starting with v1.3.0, the viewer checks the latest stable release on this repository when the window opens. No sign-in is needed. It verifies an RSA-SHA256 signature on the release manifest, the executable digest and the version before use. The update signature is separate from Windows Authenticode. Windows may display a warning on the first launch.

New versions are installed in `%LOCALAPPDATA%\HM30 Viewer\versions`. Keep opening your original executable. It starts the newest verified local copy, including when offline. An idle viewer restarts automatically. If a viewing session is running when the download finishes, the new version starts on the next launch. A failed download leaves the existing copy available. A version that exits before startup confirmation is skipped on subsequent launches. The most recent updater result is stored in `%LOCALAPPDATA%\HM30 Viewer\update.log`.

## Language

Auto uses the current Windows display language at every launch. Supported choices are English, Ukrainian, German, Spanish, French, Italian, Polish, Portuguese, Russian, Turkish, Japanese, Korean, Simplified Chinese and Traditional Chinese. Regional variants use the matching translation. Unsupported languages use English.

Use the language list in the top right to switch instantly. Manual selection is saved per Windows user in %LOCALAPPDATA%\HM30 Viewer\language.txt. Select the first item to follow Windows again. Standard Windows dialogs and system error messages may follow Windows even if you select a different app language. The setup guide is available next to the language list. The control names below refer to Ukrainian.

## Getting started

1. Connect the camera to the air unit and check the link between the two powered HM30 units. Follow the manufacturer's instructions for antennas and power.
2. Connect the PC to the ground unit directly, over a router or by Wi-Fi. In **Link → Connection mode**, leave **Auto** selected or choose the connection you are using.
3. Click “Підключити”. The automatic profile tries 192.168.144.25 and .26 on port 8554, starting with /main.264, then /video1, /video2 and /ch01.264. Choose TCP or UDP explicitly if needed. Custom RTSP input takes a numeric IPv4 address and a path without credentials. “Як підключити” opens the Ukrainian setup guide. F11 toggles full screen. Esc exits full screen.

## Switching networks

Click **Stop** before switching. Select a mode and, if needed, a specific network adapter, then click **Connect**. The viewer remembers the selection per Windows user. Selecting a mode or opening the app alone makes no network changes.

- **Auto** first uses the current Windows route. If neither camera nor module responds, it looks for an adapter on the HM30 subnet, a configured route with a responding gateway or a single active Ethernet adapter. Choose a specific adapter when several cables are connected. Use Auto for custom addresses outside the four HM30 addresses below.
- **Direct cable** connects the PC's Ethernet port to the ground unit. Keep Wi-Fi connected for internet access. If needed, the viewer offers to add 192.168.144.111/32 for the session. Use this only if the address is free.
- **Via router** uses a configured route to the HM30 subnet, a shared LAN or the selected adapter's gateway. The router must already provide access to 192.168.144.0/24.
- **Wi-Fi** uses a wireless adapter with a 192.168.144.x address. Join the ground unit's Wi-Fi network in Windows first.

When temporary routes are needed, confirm the prompt in the viewer and approve the Windows elevation request. These routes affect all programs on the PC but cover only 192.168.144.11, .12, .25 and .26. The viewer leaves the default gateway, DNS, DHCP and saved routes unchanged. **Stop**, **Restore network** or closing the viewer removes the routes and address added for this session. If cleanup fails, reconnect the adapter or restart Windows.

Open **Diagnostics** to see adapter status, module replies, the route to each camera, RTSP port availability and the active video resolution and transport. An open port alone does not confirm playback.

## Controls

For SIYI addresses the viewer checks the ground unit (.12) and air unit (.11) every four seconds. These are ICMP round trips, independent of the RTSP player. A missing ping reply alone does not establish that a device is offline.

- “Вигляд” changes brightness, contrast, rotation and horizontal mirroring for the preview and PNG captures only.
- “Камера” reads the camera ID, firmware, SD status and active stream settings on SIYI UDP port 37260. Click “Оновити” to read them again. A camera without a compatible SDK may return video only.
- Choose “Відео наживо” for the main stream, “Запис на SD” for recording, or the sub stream on identified ZT6 and ZT30 models. Changing the selection reads the profile and discards unsaved edits. Resolution, codec and bitrate become editable only after a valid settings response. The numeric shortcuts fill in the bitrate field. Only the save button and confirmation send a write request. The viewer checks the returned stream ID and reads back the result. The camera selects frame rate.
- The main stream offers 720p and 1080p. A8 mini recording also offers 1440p and 2160p requests. The manual lists these recording modes, but its SDK write table only specifies 720p and 1080p. Higher settings may be rejected or require a restart. Verify the result on the device.
- “Почати запис” and “Зупинити запис” operate the camera recorder. The viewer requests the status before toggling once and checks it again afterwards. If the request times out, check status before trying again. Closing the viewer does not stop the camera recorder. “Фото на SD” asks the camera to take a photo. “Знімок” still saves a PNG on the PC. Card controls depend on the camera reporting a valid recording state.
- For R1/R1M only, use the SD option with existing original curip.txt and setip.txt files. Pick an unused camera address. The app saves a backup in its local data folder. Insert the card with the camera powered off and follow the SIYI manual. No firmware is bundled or flashed by this program.
- For troubleshooting, “Копіювати діагностику” copies connection details including local IP addresses to the clipboard. The app does not upload diagnostic information. Use this viewer on a trusted local network. Earlier builds received video and read main-stream settings on an A8 mini and an R1M via HM30 Ethernet. Version 1.2.0 camera features were tested with a local simulator. Physical SD operations and profile writes remain unverified.

## References

- [SIYI HM30 v1.8, sections 6.8 and 6.10](https://res.siyi.biz/oss/other/2026/11/17/HM30_User_Manual_v1_8_f2c6af06.pdf)
- [R1/R1M camera manual, section 2](https://www.electronicscomp.com/image/catalog/R1_R1M_Recording_Camera_User_Manual_en_v1.0.pdf)
- [SIYI SDK commands in the A8 mini manual](https://www.airbot-systems.com/wp-content/uploads/2025/01/A8-mini-User-Manual-v1.6.pdf)

## Building and testing

Run python check-languages.py to check keys, placeholders and technical terms. After building, run powershell.exe -NoProfile -STA -File test.ps1 -LocalesOnly -SimulatedLanguage uk-UA to check language selection, manual switching and localized controls. Run powershell.exe -NoProfile -File test-links.ps1 to test simulated adapter selection and read-only Windows route lookup.

Extract the included unmodified FFmpeg 8.1.4 source archive from https://ffmpeg.org/releases/ffmpeg-8.1.4.tar.xz into a Linux build directory. SHA-256 is 8155BDAF6640BFCEC206D543A152832D1737A225EB64EDF7D9E4F912F0F04BAC. From inside that source tree run bash /path/to/build-media.sh with the x86_64-w64-mingw32 GCC toolchain, NASM and make on PATH. Copy ffmpeg.exe, COPYING.LGPLv2.1 and the tar.xz to obj/media in this project. Use dotnet build HM30.csproj -c Release on Windows with .NET Framework 4.7.2 targeting pack. Run package.ps1 after a successful build.

For integration tests start a fresh python fixture.py with imageio-ffmpeg installed. It listens on loopback only, TCP 18554 and UDP 37260, and exits after ten minutes. Run powershell.exe -NoProfile -STA -File test.ps1 once per fixture start. The isolated test loads the Release executable and renders the UI offscreen. The mock accepts a fixed settings change and deliberately sends a bad CRC before each valid reply.

## Signing a release

The maintainer signs the release manifest locally using a Windows CNG key. The repository contains the corresponding public key only. Run `package.ps1`, then `sign-release.ps1`, then `test-update.ps1 -Launch` with other viewer instances closed. Use the same build for the versioned ZIP and standalone executable. Publish the ZIP, `HM30-Viewer-win-x64.exe` and `HM30-Viewer-update.txt` together under a stable tag matching the project version, for example `v1.3.0`. Test a public download with `test-update.ps1 -Online -Launch`. Do not change published version numbers or reuse old ones. A fork must change the release URL and supply its own signing key and public key.

## Media engine

FFmpeg is a separate program invoked over a pipe. FFmpeg copyright the FFmpeg developers, distributed under the GNU Lesser General Public License version 2.1 or later. See the included COPYING.LGPLv2.1, corresponding source archive and build-media.sh. To use a modified media engine, substitute the rebuilt executable in obj/media and rebuild the viewer.
