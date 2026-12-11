OTA regression fixtures

OtaChecks.cs is an external STA-free console harness. Compile with .NET Framework csc and references WindowsBase, PresentationCore, PresentationFramework, System.Xaml, System.Xml.Linq.

- identity <beta-candidate> <stable-metadata-with-same-name-and-version>: inspect two same-version files, overwrite the same pathname, confirm no stale binding/file locks or attribute execution.
- stage <future-exe>: verifies a completed identity-bound partial payload through the production Stage method.
- stage-badhash / stage-channel / stage-old <candidate>: reject before a ready marker or installed-file replacement.
- apply <target> <sha256>: load the production helper assembly from its actual staging directory and invoke the real Apply method. The harness must be copied into an isolated application profile.

Fixture.cs is linked with production StudioChannel.cs and UpdateRecovery.cs and a generated AssemblyVersion (54/55). It starts as a separate process, marks health, logs completion, simulates failed startup for revision55 when fail.flag exists, and supports the real rollback entry point. Production application settings and projects are not used. Real network download and full WPF startup are separate acceptance checks.
