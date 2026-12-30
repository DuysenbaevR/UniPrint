# UniPrint

Universal Windows printer management application built with C#, .NET 10, WPF, and a Clean Architecture layout.

## Phase 1 and 2

The current implementation contains:

- `UniPrint.Core`: printer/device models and detector contracts.
- `UniPrint.Application`: scan and change aggregation service.
- `UniPrint.Infrastructure`: WMI PnP enumeration and Win32 printer queue correlation.
- `UniPrint.App`: modern WPF interface, dependency injection, and Serilog.
- `UniPrint.Tests`: mock-based unit tests.

## Build on Windows

Install the .NET 10 SDK and Visual Studio 2022/2026 workloads for WPF/.NET desktop development.

```powershell
dotnet restore UniPrint.sln
dotnet build UniPrint.sln
dotnet test UniPrint.sln
```

Open `UniPrint.sln` in Visual Studio and set `UniPrint.App` as the startup project.

The USB detector uses `Win32_PnPEntity` and WMI device change events to find USB PnP devices, then correlates printer-class or USB-print devices with `Win32_Printer` queues. Unknown USB devices are not classified as printers without printer PnP, queue, service, or model evidence.

## Phase 3

Printer discovery reads registered printers from `Win32_Printer`, including printer name, manufacturer/model,
USB, network, WSD or local connection type, port, driver, version, default status, spooler status, and driver
availability. USB queues are correlated with `Win32_PnPEntity` USB printer devices.
