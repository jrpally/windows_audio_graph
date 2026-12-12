# Architecture review

| Finding | Change |
|---|---|
| The route view owned a subprocess, parsed numeric fields, and rendered controls. A malformed channel peak could interrupt the entire monitor. | NativeRouteSource owns the process and adapts wire records into typed frames. Invalid numeric samples produce a collection gap. The next valid sample remains usable. |
| Startup and CLI export depended on the main window, and export options were duplicated. | Program composes the window and collector. SnapshotExport serves both CLI and GUI. |
| Inventory mixed the JSON data model with machine COM and endpoint registry reads. | Domain owns the snapshot contract. EndpointEffects isolates the Windows registry evidence. |
| The graph repeatedly converted identical color strings into brushes. | PipelineDiagram shares frozen brushes within its own palette. |

## Pattern map

| Pattern | Application |
|---|---|
| Adapter | NativeRouteSource converts the native TSV protocol into RouteSample and Signal. |
| Iterator | IRouteSource exposes asynchronous enumeration with cancellation and stable per-frame collections. |
| Observer | Sampled delivers live meter updates to the graph without giving the route view ownership of the graph. |
| Composite | WPF panels compose meters, labels and endpoint cards into selectable visual groups. |
| Flyweight | The renderer shares frozen palette brushes across graph elements. |
| Facade | Inventory.Read provides one operation for a bounded snapshot of native and registry evidence. |
| Mediator | Inspector coordinates selection, live sampling, freeze and view updates. This is also its remaining concentration of responsibilities. |

## Scope of the review

The native collector still combines discovery, metering and protocol output in one translation unit. Real-device routing, protected-process access and long-duration stability require hardware testing. Future independent renderers or export formats would justify Strategy. Undoable graph edits would justify Command and Memento. The current read-only inspector has no graph-editing history. Introducing all 23 GoF patterns would add structures without a demonstrated caller.
