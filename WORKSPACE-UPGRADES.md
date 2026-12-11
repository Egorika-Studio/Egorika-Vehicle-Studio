# Adding a built-in workspace

Register each new built-in workspace once in `Viewer.BuiltInWorkspacePresets` in `WorkspacePresets.cs`:

- `Id`: permanent, unique ASCII identifier; do not change it when renaming the tab.
- `Name`: initial display name, used only when creating the preset.
- `Editors`: distinctive editor kinds for recognizing existing roleless custom layouts. Use an empty array if no safe match exists.
- `Create`: a fresh valid area-layout factory. Never return or modify an existing user's layout.

The registry is shared by fresh defaults and startup/project upgrades. Do not add a new per-version conditional to `RestoreWorkspaceLibrary`. Do not register removed or experimental module workspaces in the core catalog.

New unseen presets are appended to existing tabs. Existing IDs, names, order, layouts, active selection and window bounds are not replaced. A versioned `workspacePresets/seen` list records which IDs have been offered, including deleted presets and unknown future IDs. Renames are matched by stable role, not display text. A tab blocked by the 32-tab limit stays unseen and is retried when space is available. Legacy format and wheels/handling markers are translated into this history.

The full `--check` suite invokes `CheckWorkspacePresetUpgrades`, which validates every registered factory and simulates a future addition, rename, deletion, name collision and deferred capacity. Before shipping layout changes also run the isolated multi-process workspace-upgrade acceptance harness in `verification/workspace-upgrades-b22`, which checks floating-window geometry, settings, restart and malformed history. Preserve the existing project rollback/full-suite checks.

The tracker is per workspace library: preferences and individual projects retain their own intentional layouts. Window bounds may still be clamped by the existing renderer when a monitor is absent; the migration itself does not rewrite those bounds.
