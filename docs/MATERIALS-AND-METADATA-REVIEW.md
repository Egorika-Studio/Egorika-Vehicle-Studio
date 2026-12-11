# Materials, metadata changes and vehicle-pack overview

Introduced in private beta build 11 after public stable 0.4.1.

## Materials and textures

Open **Settings > Materials and textures**, or right-click an object in the object tree. The window follows the selected object and LOD; Refresh selection and Whole model are also available. Whole model includes active tuning parts. An inactive selected tuning part must first be enabled in preview.

Rows show the material index, shader name/hash, actual texture sampler, referenced texture, resolution/format, source and available geometry UV channels. Recognized livery shaders additionally show their UV hint. This is not a claim that every sampler uses the same UV channel: custom shader routing still requires knowledge of that shader.

Resolution uses the renderer's precedence: embedded texture, loaded model/pack dictionaries, source archives, installed game and bundled shared library. Locally loaded YTDs identify their full path. Archive dictionaries record their entry path without retaining an extra strong cache of texture objects. Missing assigned maps and known decoding errors are reported separately from unassigned normal/specular samplers. `script_rt_*` textures are labelled game-generated. Finding a map does not mean every game shader effect is reproduced by the preview renderer.

Filtering supports texture, shader and source names. The selected row's full source is shown below the table; a text report can be saved. Diagnostics do not replace textures or alter material/geometry objects.

## Changes and import repairs

**Export > Compare metadata changes** compares current carcols/carvariations with source snapshots. Individual metadata exports and FiveM/RPF pack exports show a comparison before writing. Differences include attributes, values, additions, removals and list order. Ordinary XML indentation and char-array whitespace are ignored; unknown elements remain part of the comparison. Renaming a keyed record can appear as removal plus addition.

Manual carcols/carvariations imports with repairs show an Original/Current review. Selected changes can be restored before importing, or the import can be cancelled. Text-to-`value` conversions are atomic; repeated-section structure repairs are reviewed as a block. Recovery of invalid bare ampersands shows the original XML but cannot be reverted to invalid syntax while continuing the import. Source files are never rewritten. Automatic/archive imports retain their existing nonblocking reports and conservative repairs.

Source snapshots are stored as opaque XML text in projects, separate from active metadata queries. An explicit empty marker distinguishes newly created files from legacy projects. Undo/Redo retains the associated source snapshots. Old projects without snapshots use their opened state as the comparison baseline; they cannot recover edits made before this feature existed.

## Vehicle-pack overview

**File > Vehicle pack** opens the existing pack manager as a table: model, make metadata key, class, seat count, modkit, layout, check summary, source and available metadata files. Search matches model/make/modkit/layout/source; a class filter narrows the rows. Metadata parsing is cached by document identity; the grid uses row/column virtualization and preserves visible selection when refreshed.

Seat counts come from available layout metadata, with the configured game's catalog as a fallback. A dash means the layout or count is unavailable. Check summaries use exact pack owner IDs, including when two sources contain the same model name. Selected vehicle issues opens its existing diagnostics. Double-clicking an owning conflict opens a vehicle; Carcols/Carvariations buttons open the corresponding workspace. Metadata warnings remain nonblocking.

Pack source snapshots persist in `pack.xml`, including a marker for a newly created metadata file without a source. Legacy packs use their saved state as the initial baseline. Pack comparisons retain vehicle ownership and file names. A failed current-vehicle save prevents navigation/import from discarding that work.

## Verification

The beta build's full application suite covers original/new project snapshots, metadata comparison and selective restoration, pack persistence/filtering, material sampler provenance, prior livery/wheel fixes and game reconnection. A separate WPF harness renders the actual windows at normal and small sizes, checks local-YTD provenance, saves/reopens an edited project and exercises selective import repair undo. Local evidence is under `verification/review-workflow-041/` (excluded from source publication).
