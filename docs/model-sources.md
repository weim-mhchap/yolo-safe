# Model source and license ledger

No model binary is distributed in this repository. Deployment is blocked until each row below is completed from the reviewed internal or upstream artifact and its matching files are copied manually under the executable-adjacent `Models` directory.

| Purpose | Source artifact / immutable revision | Code license | Weight license | Training-data caveats | SHA-256 | Validation status |
|---|---|---|---|---|---|---|
| PersonPhone | Megvii YOLOX Nano COCO `0.1.1rc0` | Apache-2.0 | Apache-2.0 | COCO classes; application uses `person` and `phone` | `c789161ed43c8269fcd4e67c67eeeb4e80c622da2eb296a20bc6007bd18a0b7d` | Runtime contract validated |
| SafetyHelmet | `yihong1120/Construction-Hazard-Detection` revision `8d11e938` YOLO26n | Not evaluated for this learning prototype | Not evaluated for this learning prototype | `Hardhat`, `NO-Hardhat`, and `Person` are mapped to `helmet`, `head`, and `person`; validate on site footage before enforcement | `7ca70d6e0fe0cb80dfa66854a0c5021ffd11b06b12f9691c8b196026a0b86c50` | Runtime contract validated |

An upstream repository's code license does not automatically grant rights to its weights or training data. Review and preserve the actual weight license as `LICENSE.txt`; keep its source/revision and SHA-256 in `manifest.json` and this ledger. Do not substitute an unreviewed community weight.

The runtime supports raw YOLOX `[1, anchors, 5 + classes]`, deployment-wrapped YOLOS `[1, queries, 5 + classes]`, and NMS-free YOLO26 `[1, 300, 6]` outputs. The manifest's tensor names, shapes, color order, normalization, strides, labels, and hash must describe the exact exported ONNX artifact.
