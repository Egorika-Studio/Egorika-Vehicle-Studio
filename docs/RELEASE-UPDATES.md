# Public installation and update delivery

The application and universal installer use `Egorika-Studio/Egorika-Vehicle-Studio`. Private beta archives are independent. Public downloads need no application accounts or GitHub login.

## Existing 0.3.10 installations

The original 0.3.10 executable checks GitHub on startup. A newer stable `vMAJOR.MINOR.PATCH` release makes its `↓` notification visible only when the matching `payload-vMAJOR.MINOR.PATCH` release provides a verifiable `EgorikaVehicleStudio.exe` asset. The user confirms downloading; replacement is applied on restart.

The new executable prepares missing support files before opening the editor. Current full packages include `runtime/support-version.txt`. A stale marker triggers the version-specific, size/SHA-256-verified support ZIP; its marker is committed after its resources. Complete legacy installations without a marker remain accepted, so local unpublished installations do not acquire an unnecessary network dependency.

## Universal installer

`package-universal-setup.ps1` produces a version-independent online launcher and a small ZIP suitable for 5mods. Its own bootstrap version is separate from the application version.

At each installation it reads GitHub's latest stable release and its matching payload. It downloads and checks `VehicleStudioInstallEngine.exe`, then runs the version-specific native engine with the selected folder/language/shortcut options. Thus future resources and installation metadata come from the future engine rather than a file list frozen in the launcher.

Compatibility with existing 0.3.10 releases is retained: if their payload has no native-engine asset, the launcher verifies the original version-specific online bootstrap and reads its embedded `engine` resource in an isolated reflection-only AppDomain. It does not run a second setup UI. Both paths validate the native engine's product/version before installation. A newer installed executable blocks a downgrade, including a second check after downloading.

## Release layout

| Release | Visibility/type | Required files |
|---|---|---|
| `payload-v0.4.1` | Public prerelease; never Latest | `EgorikaVehicleStudio.exe`, `EgorikaVehicleStudio-Windows-x64.zip`, `VehicleStudioInstallEngine.exe` |
| `v0.4.1` | Public stable, marked Latest after payload verification | `EgorikaVehicleStudio-UniversalSetup-Windows-x64.exe`; complete offline setup may also be attached |

`package-release.ps1` exports the real native engine to `dist/vVERSION/VehicleStudioInstallEngine.exe`. The engine under `verification-engine/` uses a separate test AppId and must not be published as a production payload.

Publish/verify all payload assets before making the stable release Latest. GitHub asset sizes and SHA-256 digests must match the locally tested files. The original 0.3.10 client depends on the exact tag/EXE name above. A prerelease or a private beta does not notify production installations.

Run `prepare-public-release.ps1` to validate the local application, resource marker, ZIP and production native engine and create `PUBLICATION-PLAN.json`. It uploads nothing. Commit the reviewed release source before creating its public tags, so GitHub's source archives match the binaries.

The legacy version-specific online installer can remain as a compatibility asset. Do not replace its name with the universal launcher: the universal launcher's distinct filename prevents recursive downloading.

## 5mods

Upload `EgorikaVehicleStudio-UniversalInstaller-GTA5-Mods.zip` once to replace the version-pinned package. Afterwards, application releases can be delivered on GitHub while 5mods description/changelog edits do not require uploading an unchanged ZIP. A new ZIP is needed if the universal launcher itself changes.

The 5mods edit page has separate file-upload and metadata-save sections. Editing text alone leaves the file behind the Download button unchanged. No 5mods content is modified by the packaging scripts.

The universal launcher follows the public Latest stable release. Preparing or publishing a private beta does not change its target; a new stable becomes available only after its complete payload and installers have been published with the layout above.
