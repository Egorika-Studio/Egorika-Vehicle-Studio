# Maintenance and wheel workflows

Retained in the clean beta23 host. Experimental Handling is detached; see [module return notes](../HANDLING-MODULE-RETURN.md).

## Wheel editor

Normal and custom slots remain independent. Original version previews the source record's names and rimRadius without applying that comparison to the car. A Changes window compares the source/current XML. Check wheels verifies assigned records' model assets, display-name keys and finite positive rimRadius; intentional same-asset standard/custom pairs are informational. Missing textures are reported for the selected rendered wheel. Warnings do not rewrite bindings or prevent export.

A bounded six-entry cache reuses prepared geometry/raster scenes by actual asset/texture identity, source context, tyre state and rimRadius. One geometry task per editor is active; stale queued selections are discarded. Re-selecting an already applied equivalent preview does not rebuild fitted vehicle wheels. File identity/source changes invalidate cached results.

## Bug reports

Help > Bug report shows the full proposed content before saving a ZIP. It contains version, Windows build/runtime/render information and the active preview context. The user can add up to five recent crash/save/import logs and material diagnostics. Known access-token formats, authorization lines and the user-profile path are redacted. Settings, credential files, model files and project archives are not selected. Nothing is transmitted automatically; users should review the preview before sharing it.

## Downloads, repair and recovery

Application update/support transfers retain identity-bound partial files after an interruption. Resume uses HTTP Range where supported; a server returning a full response restarts the partial file safely. Size and SHA-256 must match before staging an update. Beta redirects retain repository pinning and never forward authorization to asset storage. The update dialog provides progress and Pause. Pending verified candidates are applied in version order.

Help > Repair application files downloads this client's verified support bundle and queues repair for the next launch, before runtime libraries are loaded. The EXE, settings and projects are not replaced by resource repair. The resource marker is committed only after copying; an incomplete-copy marker prevents accepting interrupted repairs. Changed destinations have rollback copies, and failed/locked writes retain retry state. Startup also detects a damaged pinned CodeWalker library. A new copy can be retried after releasing the lock.

Updates retain the previous EXE and a startup health record bound to executable hashes, versions and channel identity. If the previous updated process exited without reaching a rendered interface, the next launch offers rollback. A successful rollback restores the old EXE and preserves settings/projects; the failed build remains in the staging directory. This is startup recovery, not a guarantee against crashes after normal operation. Existing beta11 update staging is recognized on first beta12 launch.

The universal stable installer also uses resumable verified transfers and an independent stable download cache. Bootstrap 1.0.0.1 is prepared/tested locally; the published stable installer is not replaced as part of this beta release. Code-signing work was cancelled at the user's request; no certificate, account or payment was created.

## Project safety (beta build 14)

Saving requires every nonempty referenced source file to remain available. Missing files fail the save before replacing the destination or its backup. Discovered optional metadata may be absent; explicitly referenced files are never silently dropped. The completed archive is checked against the same size/XML rules used when opening.

Opening prepares model resources and validates the manifest before switching. The former live scene, same tuning editor, metadata, wheel meshes, presentation, undo history and save destination are retained until commit. A later restore failure rolls them back without rereading the former YFT. Temporary extraction uses a fresh owned directory and cleans failed stages. Persistence timers are suppressed during the switch.

Archive limits: at most 16,384 entries; 64 MiB project.xml; 256 MiB per XML/meta asset; 1 GiB per binary asset; 8 GiB total uncompressed. XML is restricted to depth 128 and 2,000,000 reader nodes, with DTD/external resolution disabled. Limits apply to declared ZIP sizes before extraction and to actual streamed bytes. Embedded escaped comparison XML receives the same bounded parsing. Ordinary 16 MiB compressed assets remain supported; compression ratio alone is not a rejection rule.
