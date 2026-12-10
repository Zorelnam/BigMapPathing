# ADR-0046: Camera options on their own tab, with one switch that unhooks all of them

- **Status:** Accepted (v1.0.0, 2026-12-10, player's request on behalf of users)

## Context
Users asked for the camera changes to be in a separate settings tab with a toggle that turns them off completely
(after the Simple Camera Setting / Camera+ conflict, ADR-0041). Until now the wider zoom range's hooks on
CameraDriver (Update, CameraDriverOnGUI, CurrentZoom, Expose, RememberedCameraPos.ExposeData) were always installed
at startup (they restored vanilla's range themselves when the range was set to vanilla); markers and hidden labels
were already hooked only while on (UiHooks, ADR-0011).

## Decision
- New "Camera" tab (between "Drawing and UI" and "Colonist bar") with the camera section moved there.
- New setting `cameraFeatures` (on by default: the behaviour so far). Off: the zoom-range hooks are unpatched at once
  through UiHooks (id gabri.bigmappathing.ui.camera), the zoom range and pan speed are put back to what was there
  before (unless a camera mod owns them), and pawn markers / hidden labels are unhooked too. The sub-settings are
  kept for when it's switched back on. Takes effect immediately; no restart.
- Folded into the unpublished 1.0.0 release.
