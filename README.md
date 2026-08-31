# Unity AR Scene Automation Toolkit

> 41 one-click Unity Editor tools that turn an Excel procedure spec and a
> 3D model into a fully wired, ready-to-play AR scene — what used to be
> days of manual scene-building drops to minutes.

A library of Unity Editor scripts built for a production interactive AR
pipeline: every removal/installation procedure for a product line lives
in a structured Excel workbook (see
[`service-manual-rag-chatbot`](https://github.com/SaranCJ/service-manual-rag-chatbot)
for the same schema on the data side); these tools turn that spreadsheet
plus a CAD-derived 3D model into a scene — GameObjects created and named
to spec, source data stitched to the right procedure objects, per-step
visibility state kept consistent, and everything validated — all from
one menu, `Automate_`, instead of by hand.

## Why this exists

Building an interactive AR walkthrough scene by hand — one GameObject
per component, wired to the right animation, the right visibility state
at each step, the right procedure metadata — doesn't scale past a
handful of products. This toolkit turns each of those repetitive,
error-prone steps into a menu click driven straight from the same Excel
spec that already defines the procedure, so scene assembly time drops
from days to minutes and a spreadsheet typo shows up as a validator
error instead of a scene bug discovered later.

## What's here (41 tools, grouped by what they do)

**Excel → scene generation**
- `CreateAllSeqFromExcel` — reads the `01_English_Sequences` sheet
  (NPOI) and generates the matching GameObject hierarchy directly in
  the open scene.
- WebGL scene setup — prepares a scene for the WebGL/interactive-viewer
  output path.

**Data stitching** — binding scene GameObjects to their source procedure
data, so the scene reflects the spreadsheet rather than duplicating it
by hand:
- Source → ProcedureObj stitching, AlignmentBox data stitch, Multiple
  Model-Target data stitch, missing-sequence recovery straight from
  Excel, and three "Extra Content" rebind modes (all steps / MT-only
  steps / just the current selection).

**Ground Holder / hide-list management** — the per-step visibility state
(which parts are hidden once a cover comes off) is itself scene data
that has to stay in sync as content changes:
- Sync, clean, and clone-aware list maintenance so a duplicated object
  doesn't silently duplicate its hide-list entry too.

**Transform & pivot utilities**
- Copy/paste transform values and center-position across objects
  (hotkey-bound), batch pivot-point and camera-point creation from a
  selection, tag/flag creation centered on selected objects.

**Validation**
- Content-object and "Extra Content" validators that scan the scene and
  report exactly what's missing or misconfigured, a missing-GameObject
  finder, and an Animator-usage finder for cleanup before a build.

**Content structure**
- Clone-sequence-holder creation, initial nesting-parent setup, bulk
  step-children deletion, sequence-ID reselection, mesh-selection
  helpers.

**Materials & rendering**
- Batch material application, outline-material cleanup, receive-shadow
  disabling across all meshes in a selection.

**Animation**
- BlendShape animation generation, spline-following arrow placement for
  routing/cable-path visualization, routing-animation generation.

Every tool is registered under Unity's menu bar (`Automate_/...`, plus a
few under `GameObject/` and `Tools/` where that fit the existing
convention better), most as a `MenuItem` one-liner, several as a full
`EditorWindow` with its own UI for tools that need input (file pickers,
scrollable validation reports, tree-view checklists).

## A note on reuse

These scripts are written against a specific production project's scene
conventions — a `SequenceDataSource`/`ProcedureObj` data model, "Ground
Holder" hide-lists, a particular Excel schema (documented in the
`service-manual-rag-chatbot` repo linked above). They aren't a drop-in
package for an arbitrary Unity project without adapting those hooks —
this repo is published as source, showing the technique (Excel-driven
scene generation, validated data stitching, hide-list state management)
rather than as a plug-and-play asset.

**Requires:** Unity Editor, and [NPOI](https://github.com/dotnetcore/NPOI)
(via NuGet or the Unity NuGet registry) for the Excel-reading tools.

## Built with

Unity Editor scripting (C#) · [NPOI](https://github.com/dotnetcore/NPOI) (.xlsx parsing)

## License

MIT — see [LICENSE](LICENSE).

---

**Saravanan Venkatesan** · AI Automation & Industrial XR Engineer · [github.com/SaranCJ](https://github.com/SaranCJ)
