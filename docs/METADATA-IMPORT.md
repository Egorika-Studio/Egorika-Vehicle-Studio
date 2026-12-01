# Metadata checks in the local 0.4.1 build

Metadata checks now run during import. Carcols, carvariations and wheel metadata
use the same importer for loose files and metadata extracted from archives.
Vehicle-pack metadata also uses its XML recovery reader.

Repairs are made to an in-memory working copy. Import never overwrites the source
file or game archive. The repaired data is saved with the project and included in
subsequent exports. A modeless import report lists corrections and unresolved
warnings, with an additional `logs/meta-import-*.txt` report.

Automatic repairs are deliberately limited to changes with an unambiguous meaning:

- Escape bare ampersands in XML text/attributes, preserving entities, comments,
  CDATA, declared encodings and Unicode BOMs. Invalid encoded bytes are rejected.
- Remove identical repeated singleton sections and identical vehicle/kit records.
- Join repeated known list sections without changing entry order or unknown data.
- Remove redundant kit/window references.
- Convert valid text-form numeric/boolean fields to the required `value` attribute;
  normalize supported boolean notation.

Conflicting records/values and invalid IDs are preserved and reported. No unused
kit ID, paint ID or light ID is invented. Repeated linked-model instances and
turnOffBones entries are retained. Wheel category positions, including empty
categories, are retained. Unknown elements/attributes are preserved.

Unrecoverable syntax (such as truncated XML), prohibited DTDs and corrupt encodings
are reported instead of guessing missing structure or replacing open editor data.
During automatic model loading, the model can still open with an import warning
when a companion metadata file cannot be read.

Export is no longer blocked by the metadata conflict validator. The exported scope
is checked after writing, and any issues appear in a modeless warning report.
Unrelated metadata does not produce an export warning. Single-vehicle carvariations
export emits the selected entry; when updating an adjacent destination file, all
old entries for that vehicle are replaced by that entry and other vehicles remain.

FiveM/RPF pack export preserves differing metadata records with warnings rather
than silently choosing a definition or blocking for a modkit ID collision.
Impossible file operations, conflicting binary assets, invalid editor input,
unreadable project assets and incompatible XML roots remain actionable errors.
Missing metadata/field/reference diagnostics are warnings; no guessed data is inserted.

The original game carvariations file from `mpsecurity` contains two `comet7`
entries with lightSettings 93 and 0. Import keeps both and reports their difference;
their presence does not block carcols export. Game files are not changed.

The initial implementation and validation were local. The user subsequently
authorized publication of private beta build 7 on 30 November 2026; that beta was
uploaded as `v0.4.1b7` / `payload-v0.4.1b7`. Public stable remains 0.3.10.

## Whole vehicle-pack checks (local beta build 7)

Adding/updating/removing cars or attaching source metadata schedules a debounced,
background check of the entire pack, including saved project assets. The report
identifies both cars, the metadata file/key, and differing fields and values. A
selection in the report selects an owning car in the pack list. The report updates
after edits; it is available without opening a vehicle through Check metadata
conflicts or Check pack. Missing saved projects stay in the pack and are reported,
rather than being silently omitted on restart.

Source identity is persisted alongside each pack entry. The same name from another
folder/archive/project adds a separate entry and produces a duplicate-model warning;
it does not overwrite the existing car. Opening the pack's managed project updates
that same entry.

Checks cover case-insensitive model names and JOAAT hashes, conflicting named
definitions (handling, layouts, vehicles, variations, kits, texture-parent links,
light/siren definitions), kit IDs, metadata roots, required vehicle identity/reference
fields, color/plate/variation fields supported by the existing validator, primary
model files, and binary file-name collisions. Identical shared definitions/files
are allowed. Asset hashes are cached by project length and modification time.

Both FiveM and RPF are compared with the configured installed GTA V, during pack
checking and before export. The game's effective definitions follow DLC/patch
priority. The checker shows occupied kit IDs, changed game definitions, stock model/
texture file-name matches, and unresolved handling/layout/kit references. Repeated
checks reuse an index for the same set of requested definitions.

A match with a stock file or a modified stock metadata entry is labelled
**Override / streaming**. This can be an intentional streamed replacement with new
tuning; it is not an error and never causes automatic renaming or a blocked export.
Differences inside the pack and occupied IDs remain warnings for review. Game asset
matches compare names, not bytes. An installed game is a reference, not a complete
description of another FiveM server's build, scripts, resource order or other packs.
Unavailable or unreadable game metadata is explicitly reported as an incomplete check.

Export remains advisory for metadata conflicts, preserving differing records. Two
different binary files cannot occupy the same output path: that case identifies
both owners and stops the write without overwriting data. Exported RPF files are
reopened before replacing the destination: content/setup registration, enabled
files, written metadata, and the nested vehicle asset archive are verified. This
checks supported structure/references, not every engine-specific rule of every
custom metadata schema.

Evidence: `verification/pack-conflicts-041/` contains the automated data/UI checks,
full application check log, rendered report, and private publication metadata.
