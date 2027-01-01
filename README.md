<p align="center">
  <img src="WattSpent/Assets/Mascot.png" width="112" alt="">
</p>

# WattSpent

How much does a night of gaming add to your electricity bill? WattSpent is a free Windows app that estimates what each PC session costs in your currency. Start a session, minimise WattSpent to the tray, and check the cost when you're done.

## Beta testers wanted

I've tested CPU readings on a Ryzen 5 5600 and an Intel Core i7-8565U, and GPU readings on a GeForce RTX 3060 Ti. I still need testers with **dedicated AMD Radeon or Intel Arc GPUs**.

If you try it, please open a GitHub issue with your CPU, GPU, Windows version and which readings showed up. Reports of working setups help too.

## Getting started

1. Download `WattSpent-win-x64.zip` from [**Releases**](https://github.com/listie5/WattSpent/releases) on GitHub.
2. Extract the ZIP and open `WattSpent.exe`. The 64-bit Windows build includes .NET.
3. Let WattSpent detect your country and currency, or enter the price per kWh from your bill, or pick a country to use a regional estimate.
4. Choose your power supply's wattage and 80 PLUS rating, or select **I don't know**.
5. Click **Start session**. When you're finished, click **Stop session**. You can revisit saved sessions in **History**.

<img src="docs/wattspent-dashboard2.png" width="740" alt="WattSpent showing live hardware readings, estimated wall power and the cost of a running session">

## Why I built it

I wanted to know what I was paying to run my PC while gaming or working. I could already see how many watts my CPU and GPU were using, but I still had to estimate the rest of the PC's power draw and work out the cost myself.

## How accurate is it?

I plugged my PC and both monitors into a power meter to see how close WattSpent would get while I was gaming. On my Ryzen 5 5600 and RTX 3060 Ti, WattSpent usually read **10–15 W higher** than the meter. I checked the video every 10 seconds and got an average difference of **12.4 W** across six readings.

[Watch WattSpent and the power meter side by side (52 seconds, MP4)](docs/wattspent-meter-test.mp4)

So what does that mean for a night of gaming? At my electricity rate of 8.02 Kč/kWh, if WattSpent reads 15 W too high for an hour, it'll overestimate the cost by 0.12 Kč.

I put in 50 W for my two monitors combined, but their power draw doesn't stay constant. The hardest part for me was figuring out what to put under **Other components**. I went with 25 W for my motherboard, RAM, SSD, fans and USB devices. I can't tell from the meter how much each one draws, so your results could be quite different from mine, because it really depends on your system.

### What goes into the estimate?

With a dedicated GPU, WattSpent needs both CPU package and GPU board power. With integrated graphics only, it uses CPU package power because that reading can already include the GPU. There's no separate iGPU reading.

I use **30 W on desktops** as a starting point for the motherboard, RAM, drives, fans and USB devices like your keyboard and mouse. On laptops I use **5 W**, including the built-in screen. WattSpent picks the default based on what Windows reports. You can change it under **Configuration → Other components**.

Power supply losses are based on 230 V EU efficiency estimates, or 88% efficiency for an unknown power supply. The estimate doesn't track battery charging or discharge.

If you want to include external monitors, turn them on under **Configuration → Monitors**. I use **30 W per screen** by default. If you know what yours draw, select **Custom total** and enter the combined wattage. Keep monitors out of **Other components** so WattSpent doesn't add PC power supply losses to them.

WattSpent calculates the session cost from the energy recorded over time and your price per kWh. Gaps in monitoring are marked as skipped. Speakers and other separately powered devices are excluded.

### Why 30 W per monitor?

I compared six gaming monitors using PRAD’s power measurements at 140 cd/m². They averaged 21.5 W. I use 30 W to leave some room for brighter settings. The refresh rates listed are the models’ advertised maximums.

| Monitor | Size | Maximum refresh rate | Measured power at 140 cd/m² |
|---|---:|---:|---:|
| [ASUS VG258Q](https://www.prad.de/testberichte/test-asus-vg258q-gaming-monitor-mit-geschwindigkeitsrekord/2/) | 24.5″ | 144 Hz | 12.9 W |
| [ASUS PG259QN](https://www.prad.de/testberichte/test-asus-pg259qn-360-hz-gaming-monitor-rockt/2/) | 24.5″ | 360 Hz | 21.5 W |
| [MSI Oculux NXG253RDE](https://www.prad.de/testberichte/test-msi-oculux-nxg253rde-pro-gaming-mit-360-hz/2/) | 24.5″ | 360 Hz | 28 W |
| [LG 27GP850-B](https://www.prad.de/testberichte/test-lg-27gp850-b-gaming-monitor-mit-nano-ips/2/) | 27″ | 180 Hz | 22.1 W |
| [AOC C27G2ZU](https://www.prad.de/testberichte/test-aoc-c27g2zu-240-hz-curved-gaming-monitor/) | 27″ | 240 Hz | 18.8 W |
| [Philips 27M2C5500W](https://www.prad.de/testberichte/test-philips-evnia-27m2c5500w-tolles-gaming-gut-und-guenstig/2/) | 27″ | 240 Hz | 25.8 W |

<img src="docs/wattspent-history.png" width="520" alt="A saved session with duration, energy, cost, average power and peak power">

Settings and session history stay in `%LOCALAPPDATA%\WattSpent`. Interrupted sessions are recovered up to the last 10-second checkpoint.

## Building from source

On Windows, install the .NET 10 SDK specified in [global.json](global.json). From the repository root, run

```powershell
dotnet run --project WattSpent/WattSpent.csproj
```

To publish the standalone Windows x64 executable, run

```powershell
dotnet publish WattSpent/WattSpent.csproj -c Release -p:PublishProfile=Standalone
```

## AI assistance

Codex was used during development to assist with technical research, collecting national electricity rates, understanding unfamiliar concepts, generating repetitive code, refactoring and debugging.

The application mascot was also created using AI. I understand why AI-generated art is frustrating for many artists, and I’d love to commission a new version from an illustrator. My budget is limited, but if you’re interested, feel free to reach out with your rates.

## Licence

[GNU General Public License v3.0](https://www.gnu.org/licenses/gpl-3.0.html)

WattSpent - Copyright © 2026 listie5
