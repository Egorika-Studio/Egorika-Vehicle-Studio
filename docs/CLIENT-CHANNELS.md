# Stable and private beta clients

Both clients use the same source tree with explicit build profiles. A beta file
cannot be packaged as stable merely by renaming it.

| | Stable | Beta |
|---|---|---|
| Program name | Egorika Vehicle Studio | Egorika Vehicle Studio Beta |
| Displayed version | 0.4.1 | 0.4.1beta |
| Assembly version | 0.4.1.0 | 0.4.1.4, 0.4.1.5, … |
| Default directory | `%LOCALAPPDATA%/Programs/Egorika Vehicle Studio` | `%LOCALAPPDATA%/Programs/Egorika Vehicle Studio Beta` |
| Repository | `Egorika-Studio/Egorika-Vehicle-Studio` | `Egorika-Studio/Egorika-Vehicle-Studio-Beta` (private) |
| Update selection | Latest stable release | Highest completed beta prerelease |

Installers, uninstall entries, shortcuts, settings, sessions, caches and pending
updates are separate. Beta does not automatically import old shared settings.
Projects can be opened explicitly in either client. Archive builds b1–b3 used the
old common client identity; use the new Beta installer in its separate folder.

The version tooltip identifies the beta build. Tags use `v0.4.1b4`, `v0.4.1b5`,
etc. The fourth assembly-version component orders builds while the UI keeps the
requested `0.4.1beta` label.

## Private access

The beta client uses an existing noninteractive Git Credential Manager GitHub
sign-in where available. Otherwise use **Settings > Beta update access** with a
fine-grained token limited to the private beta repository and **Contents: read**.
GitHub documents this permission for [release asset downloads](https://docs.github.com/en/rest/releases/assets#get-a-release-asset).

An explicitly entered token is protected with Windows DPAPI for the current
Windows user. Credentials are excluded from projects, installers and release
assets. Stable never uses beta credentials. Authentication is sent only to the
pinned repository's GitHub API; redirected signed asset downloads do not receive
the authorization header. No Vehicle Studio account service is introduced.

The complete offline beta installer can run without Git or an active GitHub
session. Private OTA additionally requires access to the private repository.

## Updating

Automatic checks display the update icon. Click it, confirm the download, close
the beta application and launch it again. The updater verifies the published
size and SHA-256, the assembly name/version and the compiled channel identity.
The next launch checks the matching resource bundle from the same repository.
Resource markers are committed only after the complete verified copy. Compatible
unchanged resources are reused: the resource identity is independent of the EXE
build. `BETA-RESOURCES` pins the resource payload and
`BETA-RESOURCES-COMPATIBLE` lists other byte-verified compatible markers. Update
these files when preview resources change. Build 6 accepts the verified build-4
and build-5 resources and needs only the small EXE update.

An installer rejects a folder belonging to the other client and a newer installed
build. A staged EXE from the other channel cannot replace the client. Resource
bundles also include `runtime/client-channel.txt` and a version marker.

## Local build commands

Use `build.ps1 -Channel stable` for stable and
`build.ps1 -Channel beta -BetaNumber 4` for beta. Package the tested EXE with the
same arguments to `package-release.ps1`. Stable defaults to `dist/v0.4.1`; beta
defaults to `dist/beta/v0.4.1b4`. A beta installer always includes all resources.

Private releases have a user-facing tag plus `payload-<tag>` for the verified EXE.
The support ZIP belongs to the pinned resource release; EXE-only builds reuse it.
Finish uploading the payload before publishing the beta release.
Do not mutate existing beta build tags. Publishing beta never updates the public
stable release. Public stable publication is performed separately from beta publication.

## FiveM validation

Whole-pack checks compare both the resource's supported metadata and the installed
GTA V. Matches with stock assets and modified stock records are labelled as possible
streaming overrides, not errors. Internal conflicts between pack vehicles and
occupied kit IDs remain warnings. Export is not blocked by metadata diagnostics.
The installed GTA V is a reference, not an authoritative description of another
server's game build, scripts or resource load order. Unknown metadata types are
syntax-only checks; full server compatibility is not claimed. See
`METADATA-IMPORT.md` for scope and local build-7 evidence.
