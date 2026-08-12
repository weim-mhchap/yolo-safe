# Model source and license ledger

No model binary is distributed in this repository. Deployment is blocked until each row below is completed from the reviewed internal or upstream artifact and its matching files are copied manually under the executable-adjacent `Models` directory.

| Purpose | Source artifact / immutable revision | Code license | Weight license | Training-data caveats | SHA-256 | Validation status |
|---|---|---|---|---|---|---|
| PersonPhone | Record before deployment | Record before deployment | Record before deployment | Record before deployment | Copy to `manifest.json` | Not supplied |
| SafetyHelmet | Record before deployment | Record before deployment | Record before deployment | Record before deployment | Copy to `manifest.json` | Not supplied |

An upstream repository's code license does not automatically grant rights to its weights or training data. Review and preserve the actual weight license as `LICENSE.txt`; keep its source/revision and SHA-256 in `manifest.json` and this ledger. Do not substitute an unreviewed community weight.

The current runtime supports a raw YOLOX-style `[1, anchors, 5 + classes]` output with class-aware NMS. The manifest's tensor names, shapes, color order, normalization, strides, labels, and hash must describe the exact exported ONNX artifact.
