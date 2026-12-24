<p align="center"><img src="assets/logo.png" width="140" alt="Golf Bay Control logo"></p>

<h1 align="center">Golf Bay Control</h1>

<p align="center">One window that runs a golf simulator bay: programs, screens and shutdown.</p>

<p align="center"><img src="docs/main.png" width="640" alt="Golf Bay Control main window"></p>

## What it does

| Button | Result |
| --- | --- |
| **Start Golf Bay** | Turns on the chosen Roku TVs and projector, sets up the screens, opens ProTee Labs on the active wall TV and GSPro on the projector |
| **Swap TVs** (`Ctrl + Alt + T`) | Moves the launch monitor software to the other TV |
| **Show on Both TVs** (`Ctrl + Alt + B`) | Shows the launch monitor software on both TVs. Press again to go back to one |
| **Shut Down & Lock** | Asks every open program to close, shows progress, locks the computer, then turns off the chosen TVs and projector |
| **Identify Screens** | Shows a large label on every screen |
| **Arrange Windows** | Puts GSPro and ProTee Labs back on their screens |

The projector always has its own desktop. The TV without the launch monitor software mirrors the desk monitor. When both TVs show it, the desk monitor is on its own.

Closing the window keeps the app in the system tray so the hotkey keeps working. Use **Exit** in the tray menu to quit.

## Install

1. Download **`GolfBayControl-Setup.exe`** from the [latest release](https://github.com/TheSawMill/GolfBayControl/releases/latest).
2. Copy it to any 64-bit Windows 11 computer and run it.
3. Click **Install**.

It is a single file that works offline. It needs neither .NET nor an administrator password.

<p align="center"><img src="docs/installer.png" width="520" alt="Installer with progress bar"></p>

### If Windows blocks it

The installer is not code signed yet, so Windows may object:

- **"Windows protected your PC" (SmartScreen):** choose **More info**, then **Run anyway**.
- **Smart App Control:** if this is on, it can block unsigned programs with no way to allow just one. The proper fix is to sign the installer with a code signing certificate. Check its state under **Windows Security > App & browser control > Smart App Control**.

Each release also has a `.sha256` file to check the download against.

### Update or remove

To update, run the newer installer. To remove the app, use **Windows Settings > Apps > Installed apps**.

## First-time setup

Open **Settings** and check the four screens.

- Screens are recognised by their graphics card connection, shown as a number such as `UID28930`, and by the serial number they report over the cable, if any.
- Many Roku TVs report no serial number, so two of the same model can only be told apart by the port they use. After moving a TV to another port, pick it again.
- If left and right are the wrong way round, use **Identify Screens**, then **Reverse Left / Right**.
- The hotkeys and the locations of ProTee Labs and GSPro can also be changed here.

### Turning on the TVs

**Start Golf Bay** can turn on Roku TVs that are on the same network as the PC, and **Shut Down & Lock** turns them off.

1. On each TV, turn on **Fast TV Start** in the power settings.
2. On each TV, set **Settings > System > Advanced system settings > Control by mobile apps** to **Enabled**.
3. In the app, open **Settings > Choose TVs** and tick the TVs in the bay, then pick the HDMI input the PC uses on each of them. Start switches a TV to its input if it shows something else. If one is missing, enter its IP address, shown on the TV under **Settings > Network > About**.

If a TV does not answer, Start opens the golf programs and keeps trying that TV in the background for five minutes.

While the app is running, it also asks the chosen TVs every five minutes whether they are reachable and writes changes to the log as `TV check`. This never turns a TV on.

This is the only thing the app uses the network for.

### Turning on the projector

**Start Golf Bay** can turn on an Optoma projector over Bluetooth, and **Shut Down & Lock** turns it off, if the projector has a Bluetooth adapter (some come with one) and the PC has Bluetooth.

1. Plug the adapter into the projector port with the Bluetooth logo.
2. In the projector menu, create a **Network Setup > Control Password**, then set **Network Setup > Control > BT Control** to **On** and **BT Authorization** to **Off**.
3. Set **Setup > Power Settings > Power Mode (Standby)** to **Active**. In the other modes the adapter goes to sleep with the projector.
4. In the app, open **Settings > Choose Projector** and pick the projector by its serial number.

Without **BT Authorization**, anyone in Bluetooth range can control the projector. Start waits up to 45 seconds for missing screens, or 100 seconds after turning on the projector.

## Troubleshooting

| Problem | Fix |
| --- | --- |
| "Not found" under the title | Turn that screen on. If it is on, pick it again in Settings |
| A TV refused to turn on | Set **Control by mobile apps** to **Enabled** on that TV |
| A TV did not answer | It has dropped off the network. `TV check` lines in the log show when. If both TVs drop at the same time, look at the router: scheduled restarts, or one network name shared by 2.4 and 5 GHz. A separate 2.4 GHz network is the most reliable for TVs |
| A TV shows the Roku home screen after starting | Start switches it back for the first minute. To avoid it, set the TV to turn on to the PC's HDMI input in its **Settings > System > Power** |
| The projector did not answer over Bluetooth | Close the Optoma phone app, which can block the connection, and check **Power Mode (Standby)** is **Active** |
| Screens are mixed up | Turn on both TVs and the projector, then use **Repair Layout** in Settings |
| Hotkey does nothing | Another program uses it. Choose a different one in Settings |
| A program does not move to its screen | It may run as administrator, which stops other programs from moving it |
| GSPro minimises when you click another screen | It is in exclusive full screen. Close GSPro and open it with **Start Golf Bay**, which sets it to borderless full screen |
| Something else | **Help > Open Log**, or `%LOCALAPPDATA%\GolfBayControl\app.log` |

While the projector is off, both TVs mirror the desk monitor, so no window can get lost on a TV that is off. **Start Golf Bay** separates the screens again.

Shut Down & Lock never force closes a program by itself. If one is still open after 30 seconds, it asks whether to keep waiting, force close it or lock anyway. Programs that only have a tray icon are left running.

## Development

Needs Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).

```powershell
dotnet run --project src/GolfBayControl                  # run the app
dotnet test tests/GolfBayControl.Tests                   # run the tests
dotnet publish src/GolfBayControl -c Release -o publish  # build the single file
dotnet run --project tools/AssetGen                      # redraw the logo, icon and pictures
```

The app and the installer are the same file. It acts as the installer when its name contains `Setup` or when started with `--install`.

### Publishing a release

1. On GitHub, open **Releases > Draft a new release**.
2. Create a tag such as `v1.0.0` and select **Publish release**.

The [release workflow](.github/workflows/release.yml) runs the tests, builds the installer with that version number and attaches it to the release. It takes a few minutes.

## Credits

Authored and Developed by Nicholas Miller, CEO/Lead Engineer of Miller Software Solutions.
