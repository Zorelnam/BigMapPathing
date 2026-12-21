# ADR-0075: No picture mode for LFS Colonist Portrait's bar

Status: Accepted (2026-12-21). Player: "cancel that idea then".

## Context
The player asked for a Compatibility-tab patch giving [LFS] UI Rethemed - Colonist Portrait's bar the same picture
mode as the game's bar (ADR-0071/0074 stand aside for it). Its 1.7 code: a prefix on ColonistBar.ColonistBarOnGUI
draws its own bar (BarDrawer: frames, clusters, cards, fold-outs, hover cards) and does its layout refresh, cluster and
drag-and-drop registration and its reveal / hover-unfold animations only on repaint; it also patches the draw-location
finder, the card size and the entry hit tests.

## Decision
Not built. Measured cost of its whole bar: 0.217 ms/frame (2026-12-21 12:35-12:45), so the gain is at most ~0.15-0.2
ms/frame (~0.5% TPS at 28 FPS). Skipping its repaints would need calls into its private code (fragile across its
updates) and would make its animations stutter.

## Consequences
With LFS Colonist Portrait on, the bar picture stays aside. The faster option is the game's bar with the picture.
