# Changelog

## 0.1.0-beta.3

— Optimal is now called Adaptive, and it decides when the CPU boost is worth its heat. Boost stays off while the graphics card is the limit and on battery. On mains it turns on when a game is held back by one busy CPU thread, and for desktop work. The load must be steady for 15 to 30 seconds, so switches are rare.

— Your settings are kept. `nitroctl svc profile` takes both names.

— Checked on ANV16S-41 at the desktop and with a graphics stress test. Not yet tried in a game that the CPU holds back.

## 0.1.0-beta.2

— New profile Optimal: the firmware runs in Balanced and the CPU boost is turned off in Windows. In one game scene on ANV16S-41 the CPU went from about 79 to 64 °C with almost the same frame rate. Tasks that depend on one fast core get slower.

— The mode key includes Optimal, unless you changed the cycle order. The Windows boost setting comes back when you pick another profile, stop the service or uninstall.

## 0.1.0-beta.1

First public beta. Verified on Acer Nitro ANV16S-41, BIOS V1.12, Windows 11.

— Thermal profiles: Eco, Quiet, Balanced, Performance, Turbo. The saved profile is applied at boot and after sleep.

— Live sensors: CPU and GPU temperature, fan speed, CPU load, memory.

— Keyboard lighting: static colour and effects, brightness, speed, direction, per-profile mode-key colour.

— Nitro key opens the window, the mode key cycles profiles, and a small on-screen card shows the new profile.

— Tray app, Windows service and a light session agent. Inno Setup installer, self-contained.

— Command-line tool `nitroctl` for diagnostics.

— Interface and installer in Russian or English, chosen by the Windows display language.

— Laptop models that were not verified start read-only. Writing to the firmware needs a click on Allow in the window (or `--force` for `nitroctl`).

Known limits: no fan curves, one verified model, unsigned installer.
