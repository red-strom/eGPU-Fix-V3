# eGPU Fix V3

**Does your laptop GPU lose its power limit when you connect a separately powered NVIDIA eGPU?** This Windows utility compares the internal GPU's enforced power limit with and without the dock. On a small set of driver builds, it also offers an experimental, one-time workaround.

[Download the Windows x64 beta](https://github.com/red-strom/eGPU-Fix-V3/releases/tag/v3.0.0-beta.1) · [Compatibility and test coverage](docs/technical-notes.md) · [Build from source](#build-and-test) · [Recovery](#recovery)

> [!WARNING]
> **Start with the read-only check.** The optional repair requires administrator rights and temporarily changes a Windows device setting that [Microsoft reserves for the operating system](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/hklm-system-currentcontrolset-enum-registry-tree). A power loss, forced restart, dock disconnect or driver update during that interval could leave your external GPU unable to start. Read [Recovery](#recovery) first. V3 has passed diagnostic and simulated tests. Its live repair path still needs independent hardware validation.

## Is this the problem you have?

On the original test laptop, an RTX 5070 Ti Laptop GPU had a 140 W enforced limit. Switching on a Thunderbolt dock with an RTX 3090 dropped that limit to 65 W. The laptop stayed on its original charger, and the 3090 had its own power supply. Both GPUs remained visible to Windows.

Check **the same laptop GPU by name** in both configurations. Keep the AC adapter and performance profile unchanged. GPU numbers can change when the dock connects. You can check without downloading this tool by running the following command in PowerShell.

```powershell
nvidia-smi --query-gpu=name,enforced.power.limit,power.default_limit,power.max_limit,power.draw --format=csv
```

| Reading | What to look for |
| --- | --- |
| Enforced | The active ceiling. A repeatable drop to the default value only when the eGPU is present is the symptom V3 checks. |
| Default | The driver's default ceiling. It can still show 65 W while the enforced limit is 140 W. |
| Maximum | The highest ceiling the driver reports. A healthy laptop may be below it in some power modes. |
| Power draw | Actual consumption. Low draw at idle is normal. |

If the ceiling is low even without the dock, check AC power, the laptop's performance profile and OEM power controls first. A display routed through the wrong GPU, a slow link or thermal throttling can also reduce performance. V3 does not address those problems. See the [NVIDIA power readings reference](https://docs.nvidia.com/deploy/nvidia-smi/index.html).

## Why an independently powered eGPU can matter

The two cards share NVIDIA's Windows display driver service name, `nvlddmkm`. Experiments in [NVIDIA's community discussion #1075](https://github.com/NVIDIA/open-gpu-kernel-modules/discussions/1075) suggest that NVIDIA Platform Controllers and Framework (NPCF) can select the external desktop GPU when initializing Dynamic Boost. The internal GPU then stays at its lower default ceiling. That would explain why a dock with its own power supply can trigger the symptom. This is a working explanation based on observed behavior, with no vendor confirmation for every system.

**What the optional repair does.** V3 verifies the two GPU identities, backs up the external GPU's device `Service` value and starts an independent recovery process. It briefly changes that value so NPCF can reinitialize with the laptop GPU as its candidate. It restarts only NPCF, attempts to restore the original value immediately afterward, then checks both power limits three times. It never requests a specific wattage, flashes firmware, installs a driver or schedules itself at startup.

## Before you run it

- Use x64 Windows 10 version 2004 or newer, .NET Framework 4.8, and the system-provided NVIDIA and Windows command-line tools.
- The detector recognizes selected GeForce RTX 30/40/50 laptop models paired with one GeForce RTX 20/30/40/50 desktop card. The GPU names and PCI paths must allow V3 to distinguish the cards. Some docks, direct adapters and graphics modes will fail these checks.
- **Repair is restricted to display driver 621.47 or 610.74 paired with the exact corresponding NPCF binary.** Even matching version numbers can have different binaries. Other builds are diagnostic-only where readings are available. Do not downgrade drivers or bypass checks to enable the button.
- The Windows build is unsigned. Verify its [release checksum](https://github.com/red-strom/eGPU-Fix-V3/releases/tag/v3.0.0-beta.1) or build it yourself. Keep Windows security protections enabled.

![Example of the English eGPU Fix V3 window showing 65 W enforced on the laptop and 350 W on the external GPU](docs/preview.png)

*Illustrative screen using sample data. The 130 W baseline is an example of a normal limit below the 140 W maximum.*

## How to use V3

1. **Save a baseline.** Start without the dock, plug in the laptop's original power adapter and select your usual performance mode. Open `eGPU-Fix-V3.exe`. Opening the app only reads state. Click **Save baseline** to recheck and store the current laptop limit for your Windows account.
2. **Connect the dock** using the manufacturer's procedure. Shut down first if your hardware requires it. Keep the same charger and power profile. Reopen V3 or click **Check again**. A healthy ceiling needs no intervention.
3. **Prepare for the optional repair.** Save your work. Exit games, CUDA jobs, GPU monitors and video applications. Use an internal panel driven by integrated graphics. Both NVIDIA GPUs must be idle and neither may be driving a display.
4. **Review the proposed action.** If **One-time repair** becomes available, verify the two GPU names, charger and baseline. Windows will ask for administrator permission. The app asks separately before changing the device. Cancel if anything looks wrong.
5. **Keep the dock and power connected.** Do not sleep, disconnect, restart or update drivers while the operation runs. Wait for the result. Success requires three readings at or above the saved baseline and an unchanged external GPU ceiling. V3 does not run a stress test.

A reboot, resume or reconnect may undo the effect. Check the readings before deciding whether to repeat it. Baselines expire after 30 days. Record a new baseline after changing performance profiles. [Why a button may be disabled](docs/technical-notes.md#eligibility-checks)

## Recovery

- **If the app closes unexpectedly**, stay connected and wait at least 45 seconds. The independent watchdog attempts to restore the original value. A power loss also stops the watchdog.
- **After a power loss or an unconfirmed restore**, open the same V3 executable again in Windows. If **Recover settings** is available, confirm that no repair remains active, then select it. Recovery requires one matching V3 marker and its local backup. It can work even if the NVIDIA display driver is unavailable.
- **After confirmed recovery**, save your work and restart Windows normally. Verify both GPUs in Device Manager. A normal successful repair needs no separate recovery.
- **If the eGPU is still missing or recovery is unavailable**, stop. Keep the error message and local backup, then contact the hardware vendor or a qualified technician. Do not import another computer's backup, manually edit the registry or use a V2 recovery executable.

## What has been tested?

The original **machine-specific V2** workaround produced these readings under the same short CUDA matrix workload with the dock connected.

| Metric | Before V2 | After V2 |
| --- | ---: | ---: |
| Laptop RTX 5070 Ti enforced limit | 65 W | 140 W |
| Laptop median power draw | 65.1 W | 139.7 W |
| Laptop median core clock | 1,425 MHz | 2,332 MHz |
| External RTX 3090 enforced limit | 350 W | 350 W |

A brief concurrent test also completed with the laptop GPU busy and the RTX 3090 doing light forward and backward passes. Sustained dual-GPU load was not tested.

**V3 beta** uses per-machine detection and a measured baseline. Its detector was checked in single- and dual-GPU configurations on the original laptop. The English build passed 63 offline checks, including simulated write failures, timeouts and recovery. The V2 measurements above do not establish that V3 will repair your machine.

## Build and test

Use PowerShell in the repository root on x64 Windows with .NET Framework 4.8. No administrator access, package restore or network access is needed for the build.

```powershell
.\build.ps1
```

The script compiles and runs the offline suite before building `build\eGPU-Fix-V3.exe`. It never invokes a repair. See [technical notes](docs/technical-notes.md) for the driver fingerprints, test boundaries and local storage.

## Reporting a problem

[Open an issue](https://github.com/red-strom/eGPU-Fix-V3/issues/new/choose) with the laptop and dock models, Windows build, both GPU names, driver version and enforced limits with and without the dock. Include the exact message after removing identifying details. Do not post GPU UUIDs, device instance paths, registry backups, serial numbers or credentials.

This community project is independent of NVIDIA and laptop vendors. Credit for the investigation and reversible procedure goes to the contributors in [discussion #1075](https://github.com/NVIDIA/open-gpu-kernel-modules/discussions/1075).
