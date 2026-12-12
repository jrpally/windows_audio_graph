# GraphAudio — Windows Audio Pipeline Inspector

GraphAudio is a read-only Windows desktop tool for answering “Which process is sending or receiving audio, on which device, and which channels currently carry signal?” It combines Core Audio session inventory, endpoint and session peak meters, and endpoint effect configuration in one graph.

## Build and launch

Use Windows x64, the .NET 10 SDK with desktop components, and Visual Studio or Build Tools with **Desktop development with C++** and a Windows SDK. From PowerShell in the repository root:

```powershell
.\build.cmd
& ".\bin\Release\net10.0-windows\AudioInspector.exe"
```

The build produces a WPF application and its C++20 collector. Keep collector.exe beside AudioInspector.exe. The app samples live peak levels approximately every 250 ms and refreshes route discovery approximately every two seconds.

## Reading the graph

- Follow playback downward from process to session to output. Follow capture upward from input toward its consumers.
- Green moving dashes indicate measured session activity. Blue moving dashes show an inferred route through the engine and driver stages driven by endpoint measurements. Freeze pauses the visualization.
- Endpoint channel meters use the Windows speaker mask when available. FL and FR identify front left and right. BL and BR identify the rear pair. SL and SR identify the side pair. An unspecified mask produces numbered channels.
- The mix format describes the endpoint. The active spatial format can identify Windows Sonic or Dolby Atmos. Source codec, stream sharing mode, exact audio engine host PID and per-APO processing remain unverified.
- Select a component for its observation source. The Problems tab includes collection failures, including access-denied HRESULTs. A reference example is available as a separately labeled synthetic illustration.

## Snapshots and tests

Run these commands from the repository root after building. The inventory test uses PowerShell 7.

```powershell
dotnet .\bin\Release\net10.0-windows\AudioInspector.dll --test-layouts
dotnet .\bin\Release\net10.0-windows\AudioInspector.dll --test-flow
pwsh -File .\Test-Inventory.ps1
dotnet .\bin\Release\net10.0-windows\AudioInspector.dll --snapshot snapshot.json
```

JSON exports contain inventory, associations and findings. Review process names, device identifiers and local paths before sharing a snapshot. The collector reads peak values without recording the audio waveform.

## Implementation

| Directory | Responsibility |
|---|---|
| src/Native | Core Audio enumeration and signal collection |
| src/Domain and src/Application | Telemetry records, source contract and snapshot export |
| src/Infrastructure | Collector protocol and Windows registry access |
| src/Presentation | WPF views, graph layout and animation |
| tests | Layout, flow and collector protocol regression checks |

See the [architecture review](docs/architecture.md) and [Copilot instructions](.github/copilot-instructions.md).

Configured APO assignments and server paths provide installation evidence. Runtime APO activation, ETW event correlation and Kernel Streaming topology collection are outside the current implementation.

## Microsoft documentation

- [Audio sessions](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions)
- [Channel masks](https://learn.microsoft.com/windows-hardware/drivers/audio/channel-mask)
- [Audio Processing Object architecture](https://learn.microsoft.com/windows-hardware/drivers/audio/audio-processing-object-architecture)

## Releases

A Windows x64 release includes a ZIP and SHA-256 checksum. Install the .NET 10 Desktop Runtime (x64), extract the ZIP, and launch AudioInspector.exe alongside collector.exe.

Maintainers can publish by pushing a new version tag (for example, `git tag v1.2.3` followed by `git push origin v1.2.3`). The release workflow builds the tagged source, runs the layout, flow and inventory checks, then creates a GitHub Release with generated notes. Use tags in the form vMAJOR.MINOR.PATCH.

To build and test a package locally, run `.\Release.ps1 -Tag v1.2.3` in PowerShell 7. To publish manually, use a clean checkout of the already-pushed tag, authenticate GitHub CLI with release write access, and add `-Publish`. Use one publication method per tag.

### Automatic build numbers

Every push to main or a release tag starts a numbered Windows build. The Actions run number appears in the download name and the fourth component of the Windows file version. For example, build 42 of v1.2.3 produces GraphAudio-v1.2.3-build.42-win-x64.zip with file version 1.2.3.42. Retrying the same workflow run preserves its number. Main builds use the highest reachable stable version tag, starting at v0.1.0 before the first tag. Download main builds from the Actions run. Pushing a version tag also publishes the tested files to Releases.

