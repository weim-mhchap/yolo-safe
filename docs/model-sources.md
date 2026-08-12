# Model source and license ledger

No model binary is distributed in this repository. Deployment is blocked until each row below is completed from the reviewed internal or upstream artifact and its matching files are copied manually under the executable-adjacent `Models` directory.

| Purpose | Source artifact / immutable revision | Code license | Weight license | Training-data caveats | SHA-256 | Validation status |
|---|---|---|---|---|---|---|
| PersonPhone | Megvii YOLOX Nano COCO `0.1.1rc0` | Apache-2.0 | Apache-2.0 | COCO classes; application uses `person` and `phone` | `c789161ed43c8269fcd4e67c67eeeb4e80c622da2eb296a20bc6007bd18a0b7d` | Runtime contract validated |
| SafetyHelmet | `gghsgn/safety_helmet_detection` revision `7d92ebb1` | Apache-2.0 YOLOS architecture | MIT (declared by model repository) | Seven helmet/rider classes remapped to `helmet`, `head`, `motorbike`; validate on site footage before enforcement | `af1e0feffd0fd2cdc8d0148cce9d524a4907b5fbb1da8df7773473811f8191bb` | Runtime contract validated |

An upstream repository's code license does not automatically grant rights to its weights or training data. Review and preserve the actual weight license as `LICENSE.txt`; keep its source/revision and SHA-256 in `manifest.json` and this ledger. Do not substitute an unreviewed community weight.

The runtime supports raw YOLOX `[1, anchors, 5 + classes]` and deployment-wrapped YOLOS `[1, queries, 5 + classes]` outputs with class-aware NMS. The manifest's tensor names, shapes, color order, normalization, strides, labels, and hash must describe the exact exported ONNX artifact.
