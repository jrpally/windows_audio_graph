# GraphAudio — Windows Audio Pipeline Inspector

GraphAudio is a read-only Windows desktop tool for answering “Which process is sending or receiving audio, on which device, and which channels currently carry signal?” It combines Core Audio session inventory, endpoint and session peak meters, and endpoint effect configuration in separate playback and capture graphs.

## Administrator access and graph help

Launch AudioInspector.exe and approve the Windows elevation prompt. The application and collector require administrator access. Use an elevated terminal for DLL commands, tests and packaging. Protected audio hosts may still restrict module inspection.

Click a box to read **What it does** in Overview. Select an individual effect for its role, host evidence and checks. Click a connector to see direction and evidence. Turn off **Pan (drag)** to inspect cards.

## Build and launch

Use Windows x64, the .NET 10 SDK with desktop components, and Visual Studio or Build Tools with **Desktop development with C++** and a Windows SDK. From PowerShell in the repository root:

```powershell
.\build.cmd
& ".\bin\Release\net10.0-windows\AudioInspector.exe"
```

The build produces a WPF application and its C++20 collector. Keep collector.exe beside AudioInspector.exe. The app samples live peak levels approximately every 250 ms and refreshes route discovery approximately every 500 ms plus collection time. Session state changes update the graph independently of the full inventory. Inactive and expired sessions are hidden by default. A silent active session stays visible.

## Reading the graph

- Follow playback downward from process to session to output. Open the Capture graph to follow each input through its own driver and engine stages to its consumers.
- Green moving dashes indicate measured session activity. Blue moving dashes show an inferred route through the engine and driver stages driven by endpoint measurements. Freeze pauses the visualization.
- Endpoint channel meters use the Windows speaker mask when available. FL and FR identify front left and right. BL and BR identify the rear pair. SL and SR identify the side pair. An unspecified mask produces numbered channels.
- The mix format describes the endpoint. The spatial format comes from Windows. Audio ETW optionally listens to Microsoft-Windows-Audio for new stream events. Decoded values require a uniquely correlated session instance and stream identifier. Missing evidence leaves the source codec, rate, channel mask, mode and sharing state unknown. Session meters provide channel peaks and metered channel count.
- Click any graph card to open its readable, resizable component inspector. Select individual APO entries for their supported modes, registration and DLL evidence. Selecting a meter shows its readings at the time of selection. Roll the mouse wheel over the graph to move vertically, Shift-wheel to move horizontally, or left-drag to pan. Use **Show Kernel Streaming** above either graph to scroll directly to the kernel boundary and inspect it. The Problems tab includes collection failures, including access-denied HRESULTs. A reference example is available as a separately labeled synthetic illustration.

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

Configured APO assignments and server paths provide installation evidence. Loaded indicates an exact DLL path observed in an audiodg module snapshot. Protected hosts can prevent inspection even when elevated. Runtime APO activation and KS pins remain unverified.

## Microsoft documentation

- [Audio sessions](https://learn.microsoft.com/windows/win32/coreaudio/audio-sessions)
- [Channel masks](https://learn.microsoft.com/windows-hardware/drivers/audio/channel-mask)
- [Audio Processing Object architecture](https://learn.microsoft.com/windows-hardware/drivers/audio/audio-processing-object-architecture)

## Releases

A Windows x64 release includes a ZIP and SHA-256 checksum. Install the .NET 10 Desktop Runtime (x64), extract the ZIP, and launch AudioInspector.exe alongside collector.exe.

Maintainers can publish by pushing a new version tag (for example, `git tag v1.2.3` followed by `git push origin v1.2.3`). The release workflow builds the tagged source, runs the layout, flow and inventory checks, then creates a GitHub Release with generated notes. Use tags in the form vMAJOR.MINOR.PATCH.

To build and test a package locally, run `.\Release.ps1 -Tag v1.2.3` in PowerShell 7. To publish manually, use a clean checkout of the already-pushed tag, authenticate GitHub CLI with release write access, and add `-Publish`. Use one publication method per tag.

### Automatic build numbers

Every push to main or a release tag starts a numbered Windows build. The Actions run number appears in the download name and the fourth component of the Windows file version. For example, build 42 of v1.2.3 produces GraphAudio-v1.2.3-build.42-win-x64.zip with file version 1.2.3.42. Retrying the same workflow run preserves its number. Main builds read VERSION. Bumping VERSION to an unpublished tag publishes the tested main build as that release. Download main builds from the Actions run. Pushing a version tag also publishes the tested files to Releases.


SDK 10.0.26100.0 audioenginebaseapo.h defines effect assignments 5–12 and composite lists 13–20. Composite entries use stage-mode keys 5–12; mode key 13 is software fallback. The inspector reads both MMDevices branches, HKCR registrations and matching audio processing driver-class registrations. Capture, offload and vendor components are drawn separately. Named-object discovery reads directory entries and probes section read permission. It never maps section contents. Ownership is checked separately using process snapshots.






### Tester workflow

Select **Fit graph** to see the complete path, or enable **Pan (drag)** to grab anywhere on the diagram, including over meters. Turn Pan off to inspect a component. In the inspector, **Overview** shows the route, format or effect assignment, **Diagnostic checks** distinguishes configuration, host loading and processing evidence, and **Evidence** contains the copyable identifiers and paths. Use **Set comparison baseline** on a known-good component, select another component of the same kind and open **Compare** to see field differences. The comparison lasts for the current application session. **Copy report** copies the selected report for a bug filing.

### AI diagnostic export

Use **Export AI JSON** to capture the displayed render and capture diagrams before the save dialog opens. Enable **Include inactive endpoints and sessions** for additional graph columns. The inventory includes discovered devices even when hidden. The QA section includes the current lookup, baseline and sampled history when available.

For an unattended inventory with one meter frame, run `AudioInspector.exe --diagnose AudioGraph-AI.json`. The existing `--snapshot` command skips meter acquisition. CLI exports have no interactive QA history.

GraphAudio/1.0 uses graph-local From/To IDs, with InventoryIds linking boxes to top-level Nodes and Effects. MeterId identifies the source of the reading, not an inline probe. ETW fields can be unavailable. Compare timestamps before attributing a reading to a route. Reference examples are marked synthetic. Reports contain local paths, application names and device identifiers.
Use **Capture graph > Export pipeline (.txt)** for a capture-first UTF-8 report. **Export Graph (.txt)** puts playback first. Both include the last real inventory, hidden endpoints and sessions, directed connections, configuration, meters and findings regardless of the reference example or visibility filter. Freeze before exporting to preserve a moment. Review identifiers and file paths before sharing with an AI. For unattended text export including inactive endpoints, run `AudioInspector.exe --graph-text AudioGraph.txt`.

### Graph and component diagnostics

The render graph queries media offload capability through IAudioClient2. Only a positive result shows the offload lane. Inactive stream effects are dimmed. A channel conversion badge on the engine border means the conversion stage is unknown. Session channel labels marked “order assumed” come from the meter count.

Related components are matched using endpoint identifiers and installed APO publisher metadata. A name match alone cannot establish ownership. Both graph directions have a Related components panel. The JSON report includes shared section names and changes between complete observations.
Drag a graph card to reposition it. Its meters and connections follow. Drag empty space to pan, or enable **Pan (drag)** to pan from any card. **Reset layout** restores automatic placement for the selected graph. Positions persist across live refreshes within the current application session.

### Device events and specifications

Use **Event history** to open the searchable timeline. Double-click a row to read its timestamp and evidence. Windows notifications report endpoint additions, removal, state, default role and property changes. Inventory comparisons also track sessions, effect assignments, host observations, related services and device mix changes. Notification and inventory rows can describe the same transition. A first observation does not establish that the hardware is newly purchased or installed.

**Diagnostics → Devices** shows reported endpoint metadata, SKU when explicitly provided and the configured effect count. Double-click for device details. The latest 2,000 events are retained in memory. Export AI JSON or save a QA report before closing. Freeze pauses inventory and meter updates while endpoint notifications continue.

### Reading plugin events

Open **Event history** and read **What happened**. Double-click a row for the before and after values and technical evidence. JSON reports include the same summaries.

The first sample sets the baseline. Subsequent samples compare 64-bit Windows audio effect registrations (including driver-local registrations), endpoint assignments, assigned DLL metadata and DLLs visible in audiodg.exe. A registration can appear before any device uses it. Supporting DLLs can appear without being audio plugins. Neither observation proves processing.

The monitor skips global DLL comparisons when host inspection is incomplete. Changes between samples can be missed. Copying an arbitrary file or installing a plugin used only inside an application is outside this monitor. Reports may contain local paths and class identifiers.

### Live graph changes

After the first inventory, the render and capture graphs show **Recent changes** for 30 seconds of sampled time. Gold outlines mark affected devices and effect stages. Select a change and use **Show change** to scroll to the stage or its endpoint. Hover over the selection for evidence. Event history retains older observations.

Unassigned plugin registrations appear in both graphs as system notices without an invented route. Navigation is unavailable when no matching card is visible. A highlighted stage indicates a configuration or observation change, including on idle lanes. It does not confirm that an effect processed sound.

## Feature detection

Run the x64 application as Administrator. Each inventory sample collects service registrations and states, process ancestry, readable service descendant arguments, named sections, events, mutants and semaphores, handle observations, audio host modules and endpoint topology hints. Live meters run separately. The JSON Vendor object contains the evidence, coverage errors, relationships and prerequisite results. **Review reports before sharing. Service child command lines can contain credentials or private paths.**

The collector queries process snapshots for audio hosts, listed service processes, their descendants, audio application PIDs and explicitly requested holders. Scope is limited to observed processes and sessions. Directory and handle scans happen at different instants. Access restrictions, protected processes and short-lived objects can leave gaps. An access-denied section is remembered until restart. A reported publisher is the embedded signing certificate subject when available. Trust and catalog-only signatures are not verified. File metadata is cached by path and modification time. A software or root parent and zero topology connectors are virtual-device hints.

**Related components** lists endpoint GUID matches and shared sections independently of profile files. GEN-001 compares service and configured effect file versions with the same signer. GEN-002 requires a positive render session meter, an endpoint GUID in the section name and complete observed audio-host handle coverage. GEN-003 flags an older potential client sharing a section with a service process. Shared service PIDs can represent multiple services. GEN-004 compares configured image paths against the last successful graph text or diagnostic JSON export in this run. These are investigation leads.

### Profiles and controlled comparisons

Place JSON files in profiles beside the executable. Remove the example to run with no profiles. One service name, signing subject substring or loaded module match is sufficient. Empty match arrays apply everywhere. The example is a claimed hypothesis. Expand a matched feature in the panel for individual green, red and grey checks. A red check creates FEAT-001. A green row means prerequisites met. The confidence word is supplied by the profile author. The inspector does not verify claims.

1. With the feature off, choose **Learn feature**. Wait for the prompt, switch it on externally and click **Capture**.
2. Select relevant rows, choose a profile or the default learned.json, enter a unique name and optionally generalize other GUIDs. **Preview JSON** validates the complete profile before **Save profile**. Keep the profile directory writable only by trusted users.
3. Choose **Verify feature** while the feature is on. Select a feature and endpoint, turn it off externally and capture again. Only met-to-unmet transitions are marked TURNED RED. Repeat with controls to exclude unrelated background changes.

Learning supports additional keys event, mutant, semaphore, process and absent for requirements beyond the basic schema. The {endpoint} token includes braces and {endpointBare} omits them. Wildcards use * and ?. Holder names must refer to the same full object in one namespace. Service rows learn the observed state, module rows learn the filename, and process rows learn the executable name. PID churn alone cannot establish feature behavior.

### Optional audiodg traffic

Turn on **audiodg traffic** in the toolbar to open a live ETW view. It starts disabled, independently of audio stream tracing. Only rows with one audiodg.exe endpoint and a different process are displayed. ALPC pairs use a message ID. RPC pairs require the same nonempty activity ID, interface and operation. Both require compatible timestamps within two seconds. These are correlations, not proof of a specific APO or device. RPC calls can use ALPC, so do not sum the counts.

Trace providers can emit system-wide metadata. Only bounded pending metadata is used for pairing. No message bodies are displayed or exported. Missing process observations, restricted ETW providers, missing correlation IDs and event loss can hide communication. Named pipe I/O is outside this view. Active process pairs are included in Export AI JSON under AudioHostTraffic while enabled. Freeze pauses pairing. Unchecking the option clears the view and disposes its own trace sessions.

### Checking sound enhancements

Look at Mix and the endpoint card on either graph. Select the endpoint for SFX, MFX and EFX assignments by path, slot, form, configured modes and module observation. In Diagnostics, select the device and choose Expected enhancements (Any, Enabled or Disabled). This compares a test expectation without changing Windows. Use Enabled for shared-mode effect testing and Disabled for an effects-off baseline. FX-001 flags configured software effects when the setting is disabled.

The inspector reads PKEY_AudioEndpoint_Disable_SysFx (0 enabled, 1 disabled). When absent, a matching FxProperties DWORD can supply a labeled registry fallback. Missing or unreadable evidence stays unknown. This endpoint setting does not establish individual effect execution, hardware DSP state, or an exclusive stream path.

### Multiple browser sources

The graph draws one lane per Windows session instance. A single PID can have multiple lanes. Multiple tabs can also share one audio service and one session. Click a process to check the session count and a session to inspect its instance ID. Where available, the ETW stream ID count is evidence of streams, not a tab count. The live meter feed supplements active sessions missing from the inventory. No lane is created solely because another process has the same name.

### Seeing two Chrome tabs with one Windows session

The Render graph shows playing Windows media control sessions separately above the WASAPI lanes. Apps may publish fewer media sessions than actual players. For tab-level evidence in a Chrome profile:

1. Go to chrome://extensions, turn on Developer mode, select Load unpacked and select chrome-helper from the build folder.
2. Open Graph Audio · Audible Tabs from the Chrome extensions menu. Choose a **new** local JSON file and keep the helper page open. The file is overwritten each second until stopped.
3. In the Render graph click Chrome tabs… and select that file. Use Disconnect tabs to stop reading it. Stop the helper separately to stop writing.

Only numeric tab and window IDs, muted status and observation time are written. No browsing history permission, URL, title or audio recording is required. Chrome may keep its audible indicator briefly after playback stops. Samples older than eight seconds are rejected on refresh. Each helper covers one browser profile. These reports are unverified metadata. They cannot identify a renderer PID, assign an endpoint or give a per-tab meter. Windows media controls can describe the same players. Do not sum the two counts.

Starting in v0.8.4 the Render canvas checks visible Chrome windows automatically via Windows UI Automation. Green cards identify recognized tab audio labels. Windows without a recognized audio indicator are omitted. Paused tabs can disappear when their indicator clears. Window handles are hexadecimal, tab positions start at 1 and browser PIDs may differ from the audio service PID. Page titles can resemble indicators, and language, accessibility or timing can prevent detection. Automatic detection displays tab titles and keeps window titles in the card details. Titles stay in memory and can appear in screenshots and PNG exports. Structured graph and snapshot JSON omit them. The optional helper remains ID-only. For explicit tab IDs use the helper above. A fresh helper sample takes precedence over window indicators.

Media Player cards use Windows media controls for playing and paused items. A recognized media extension is shown as a reported filename, otherwise the app shows the media title. This is metadata, not proof of the open file. Only a unique matching application and session state gets a card. Text appears in the UI and PNG, and is omitted from structured JSON.

**Export graph** on the Render and Capture tabs saves the selected diagram including offscreen nodes with the current visibility filters. Choose **Editable diagram (.drawio)** to open the dark layout in [draw.io Desktop](https://github.com/jgraph/drawio-desktop). Dashed arrows show inferred links. Hover over connectors for evidence. Choose **Directed graph (.graphml)** for [Gephi](https://gephi.org/) or NetworkX. These static files skip rasterization and omit live meters and animations. GraphML includes device and session IDs. Use local viewers for private diagnostics.

**Export graph > PNG / JPG** offers Current view and Full graph. In Save as type choose PNG for lossless text or JPEG for quality 90 at the same pixel dimensions. JPEG can be larger on dark diagrams. PNG is the default and is recommended for very large images. The exporter writes the full graph at display DPI or the current viewport at its selected zoom. The exporter streams tiled rows to one PNG without an application pixel cap or automatic resizing. Available disk space, PNG dimensions and the receiving viewer still matter. Very large exports may take time before the Save dialog opens.

### Inspecting exported boxes

In draw.io, open the link on a box to visit its detail page. Use **Back to** to return to the overview. Hover for a summary. In GraphML, select a node and inspect its description, mode and inventory properties. Viewer support varies. The file includes yWorks labels and geometry. Purple highlights the kernel driver stack. Device DSP processing is hardware-dependent. The diagram does not verify driver bindings or assign a particular audiodg host to an endpoint. Review DLL paths and IDs before sharing.

### Closing windows

Inspector dialogs are owned by the main window. Press Escape to dismiss a dialog even when a child control has focus. Dialogs have no separate minimize button. Live updates yield to Windows input. PNG compression and JPEG conversion run on a worker while WPF draws individual tiles. The graph pauses during image export. Closing the main window cancels pending tile requests. The flow tests exercise repeated native Close messages, modal owner reactivation and closing during an export.
