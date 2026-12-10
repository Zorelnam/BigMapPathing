# ADR-0048: Wider zoom range alongside Vehicle Map Framework's camera patch (Compatibility tab, Auto)

- **Status:** Accepted (v1.0.0, 2026-12-10, player: "go ahead")

## Context
Since v0.99.8 (ADR-0041) the wider zoom range stands aside when another mod hooks CameraDriver.Update / CurrentZoom /
RootSize / ApplyPositionToGameObject. Vehicle Map Framework has one transpiler on CameraDriver.Update
(VMF_HarmonyPatches.Patch_CameraDriver_Update): at the two pan clamps (`map size - 2`) it substitutes 200 while its
"draw planet" setting is on and the current map is a vehicle's map. It doesn't read or write sizeRange, RootSize,
desiredSize or CurrentZoom. Standing aside for it cost the player the wider zoom (and, until the same-day fix, left
our widened range in place, which hid stack counts).

## Decision
Compatibility entry compatVmfCamera (exact, Auto, Needs OELS.VehicleMapFramework): CameraFeatures.ReviewedPatches
accepts patches on the watched camera methods from that one class only. Any other VMF patch there, or any other
camera mod, still makes the zoom range stand aside.
