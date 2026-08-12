# Fixed ONNX model deployment

The application does not download, import, activate, or roll back models. A deployment engineer stops the application, replaces one complete fixed directory, and then restarts it.

At runtime the configured model root defaults to `Models` beside the executable. It must contain exactly these application-known directories:

```text
Models/
|-- PersonPhone/
|   |-- model.onnx
|   |-- labels.txt
|   |-- manifest.json
|   `-- LICENSE.txt
`-- SafetyHelmet/
    |-- model.onnx
    |-- labels.txt
    |-- manifest.json
    `-- LICENSE.txt
```

`model.onnx` files are intentionally ignored by Git. They are deployed locally and copied into the application output by `YoloSafe.App.csproj`; do not commit model weights or production media.

Before creating an inference session, the application checks the fixed purpose, required manifest fields, lexical root containment, file existence, SHA-256, non-empty labels and license text, the supported `YOLOX` or `YOLOS` decoder, and actual ONNX Runtime input/output metadata. Validation errors are displayable startup health data; they disable detection without preventing video preview.

Example `manifest.json` shape (replace every value with the reviewed model's real contract):

```json
{
  "purpose": "PersonPhone",
  "name": "reviewed-model-name",
  "version": "1.0.0",
  "modelFile": "model.onnx",
  "labelsFile": "labels.txt",
  "licenseFile": "LICENSE.txt",
  "sha256": "64-lowercase-hex-characters",
  "decoder": "YOLOX",
  "validationStatus": "Reviewed",
  "source": "repository release or internal training run identifier",
  "input": {
    "name": "images",
    "width": 640,
    "height": 640,
    "layout": "NCHW",
    "colorOrder": "RGB",
    "scale": 0.0039215686,
    "mean": [0, 0, 0],
    "std": [1, 1, 1]
  },
  "output": {
    "name": "output",
    "dimensions": [1, 8400, 7],
    "strides": [8, 16, 32]
  }
}
```

The last output dimension must equal `5 + labels count`. Dynamic dimensions may be recorded as `-1`; the concrete runtime shape is checked again before decoding.
