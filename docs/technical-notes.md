# Compatibility, data and verification

[Return to the guide](../README.md) · [Recovery steps](../README.md#recovery)

## Driver profiles

The driver string comes from `nvidia-smi`. V3 checks the NPCF service path and hashes the installed `System32\drivers\nvpcf.sys` file. Both fields must match a row in [Engine.cs](../src/Engine.cs). The display driver number alone cannot identify that binary.

| Display driver | SHA-256 of nvpcf.sys | Evidence |
| --- | --- | --- |
| 621.47 | `E443017CA11074A285B067A4FD2AFBAB16C44C093A8C4D26E415066E6C52989F` | Original RTX 5070 Ti Laptop and RTX 3090 setup. The earlier V2 repair was exercised on this machine. |
| 610.74 | `F4D49848837FF32DF09E5B77FC0699D338C002903070DEB581B7BDE771FC2803` | RTX 5090 Laptop and RTX 5080 eGPU profile reported by IamLumae in [discussion #1075](https://github.com/NVIDIA/open-gpu-kernel-modules/discussions/1075). This project has not independently tested that machine. |

To inspect the local build without changing it, run these PowerShell commands.

```powershell
nvidia-smi --query-gpu=name,driver_version,enforced.power.limit,power.default_limit,power.max_limit --format=csv
Get-FileHash -LiteralPath "$env:WINDIR\System32\drivers\nvpcf.sys" -Algorithm SHA256
```

The list limits exposure to unknown binaries. A matching hash does not establish safety, compatibility with a laptop's firmware or vendor support.

## Eligibility checks

| Stage | Requirements |
| --- | --- |
| Hardware | One recognized GeForce RTX Laptop GPU for a baseline. Exactly one additional recognized desktop GeForce RTX on the same driver for repair. No duplicate UUIDs or PCI addresses. |
| Device mapping | Windows and NVIDIA must agree on the device count, PCI bus address, device ID and subsystem ID. The internal path has one or two PCI hops. The external path has at least three, is deeper and reports a removable policy. These conservative heuristics exclude some valid docks. |
| Controller | The expected `ACPI\NVDA0820\NPCF` component must be running. Configuration Manager and SetupAPI must agree on the expected service properties. The tool checks the controller's last arrival time during restart. |
| Baseline | On AC power, the single-card enforced limit must be at least 5 W above default and remain stable over repeated samples. The record is tied to the internal GPU, its location and driver, and the NPCF binary. |
| Symptom | The dual-card enforced limit must match the default within the program's 0.11 W tolerance and be below the saved baseline. An arbitrary gap from the maximum does not qualify. |
| Idle state | Both NVIDIA GPUs must report display inactive, no more than 5% utilization each and less than 64 MiB of memory use each. No compute process may be listed. |
| Consent | V3 starts without requesting elevation. Repair and recovery use an administrator window with a separate confirmation. Switching to a different Windows account for elevation may hide your baseline. |

Windows reports AC status but cannot confirm that the original adapter or the same OEM performance mode is in use. The user must check these conditions. A laptop screen wired to the NVIDIA GPU may prevent repair even when no applications appear busy.

## What changes on disk and in Windows?

1. **Detection** queries local GPU and Windows device data. The utility sends no telemetry and has no network client.
2. **Save baseline** replaces the current user's `Single` value in `HKCU\Software\DockGpuFixV3`. It contains a hardware and driver fingerprint, measured limit and timestamp. A baseline is never used as a requested power setting.
3. **One-time repair** stores the external device instance, original `Service` name and recovery identifiers under `HKLM\SOFTWARE\DockGpuFixV3\Snapshots`. It verifies the local record before attempting to change the service property. The backup remains on that PC.
4. **During the repair**, the tool temporarily substitutes a unique marker for `nvlddmkm` on the external display device only. It asks Windows to restart NPCF with PnPUtil. It does not restart the display devices or modify driver files. A change in device state, rejected access or a timeout can end the attempt.
5. **Cleanup** runs on the normal path and on exceptions. A separate process watches the parent and attempts recovery on exit or after its timeout. Neither process survives a power loss. Recovery refuses unknown values and requires the exact matching local record. A missing device entry or an altered backup can prevent recovery.

The temporary device write uses a Windows-reserved location. Microsoft documents [the restriction on direct access to Enum](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/hklm-system-currentcontrolset-enum-registry-tree) and [the service property's read-only status for installers](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-service). Review [Transaction.cs](../src/Transaction.cs) before deciding whether to use the experimental action. If Windows denies a write, leave the permissions alone.

## Verification boundaries

The offline [test suite](../src/Tests.cs) runs without access to GPU hardware. It uses fabricated GPU records, in-memory read and write callbacks and a disposable child process. It covers identity changes, ordering, invalid readings, baseline expiration, unknown drivers, active displays, busy GPUs, interrupted writes, foreign changes, retries, controller timing and watchdog behavior.

The suite does not change a Windows device, test actual registry permissions, measure frame rates or validate a physical hot unplug. V3 checks power ceilings after the optional operation. It cannot guarantee performance or stability.

The Windows build uses the .NET Framework compiler. Local rebuilds may have different binary hashes. Match the published checksum to the downloaded asset, not to a separate rebuild.
