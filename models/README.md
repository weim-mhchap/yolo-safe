# Offline model packages

Model binaries are intentionally excluded from Git. A deployable package is copied into the runtime `Data/Models/packages/<package-id>/` directory only through the application import service.

Each package must contain `manifest.json`, the ONNX file, a JSON labels file, and its license file. The manifest records purpose, version, exact SHA-256, source, license, decoder/input/output contracts, dataset caveats, third-party notices, and either `BaselineOnly` or `ProductionValidated` status.

Use `tools/model-preparation/New-ModelManifest.ps1` on an approved development workstation after assembling and reviewing a package. `BaselineOnly` means the model may be used only for engineering validation and must remain visibly distinguished from production-validated models.
