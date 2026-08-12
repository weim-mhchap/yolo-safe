# Model source and license ledger

This ledger is the only input accepted by `tools/model-preparation/Get-PermissiveModels.ps1`. A source is not downloadable until its direct artifact URL, exact SHA-256, weight redistribution permission, and internal approval are all recorded. The script is for a connected development workstation only; production machines remain offline.

No model binary is approved for automated acquisition at this revision.

| ID | Purpose | Repository / release | Code license | Weight license | Dataset caveats | Decoder | Validation | Redistribution |
|---|---|---|---|---|---|---|---|---|
| `person-phone-candidate` | PersonPhoneDetector | YOLOX official repository; release/commit pending review | Apache-2.0 | Not yet confirmed | COCO provenance and pretrained-weight terms require internal review | YoloX / YoloX.Raw | Candidate only; not downloaded | Unconfirmed |
| `helmet-baseline` | HelmetDetector | SHWD dataset repository; enterprise-trained export required | MIT repository | No third-party weight approved | SHWD includes internet-sourced and SCUT-HEAD imagery; legal/data review required | YoloX / YoloX.Raw | Train/export required; not production validated | Unconfirmed |

The machine-readable block below is intentionally conservative. Empty hashes and unconfirmed redistribution status are hard stops, not placeholders for the script to guess around.

<!-- MODEL_SOURCES_JSON_BEGIN -->
[
  {
    "Id": "person-phone-candidate",
    "Purpose": "PersonPhoneDetector",
    "Repository": "https://github.com/Megvii-BaseDetection/YOLOX",
    "RepositoryCommitOrRelease": "Pending internal review",
    "DownloadUrl": "",
    "ExpectedSha256": "",
    "CodeLicense": "Apache-2.0",
    "WeightLicense": "Not yet confirmed",
    "DatasetCaveats": "COCO provenance and pretrained-weight terms require internal review.",
    "Decoder": "YoloX",
    "OutputContract": "YoloX.Raw",
    "ValidationStatus": "CandidateOnly",
    "RedistributionStatus": "Unconfirmed",
    "DownloadApproved": false
  },
  {
    "Id": "helmet-baseline",
    "Purpose": "HelmetDetector",
    "Repository": "https://github.com/njvisionpower/Safety-Helmet-Wearing-Dataset",
    "RepositoryCommitOrRelease": "Pending enterprise dataset approval and reproducible training record",
    "DownloadUrl": "",
    "ExpectedSha256": "",
    "CodeLicense": "MIT repository",
    "WeightLicense": "No redistributable third-party weight approved",
    "DatasetCaveats": "SHWD includes internet-sourced and SCUT-HEAD imagery; enterprise legal and data review is required.",
    "Decoder": "YoloX",
    "OutputContract": "YoloX.Raw",
    "ValidationStatus": "TrainingRequired",
    "RedistributionStatus": "Unconfirmed",
    "DownloadApproved": false
  }
]
<!-- MODEL_SOURCES_JSON_END -->

For the helmet detector, do not substitute a community checkpoint. Train and export an ONNX model from an enterprise-approved dataset, record the exact training source/version and license evidence here, calculate the artifact SHA-256, and obtain internal approval before setting `DownloadApproved` to `true`.
