"""Verify that a packaged OcrCad deployment has the required files and no host DLLs."""

import argparse
import os
import sys


HOST_FILES = ["OcrCad.Host.ZwCad.dll", "OcrCad.Core.dll"]
WORKER_FILES = [
    "OcrCad.Worker.exe",
    "OcrCad.Worker.dll",
    "OcrCad.Worker.runtimeconfig.json",
    "SkiaSharp.dll",
    "libSkiaSharp.dll",
    "RapidOcrNet.dll",
    "onnxruntime.dll",
]
MODEL_FILES = [
    "models/v5/ch_PP-OCRv5_mobile_det.onnx",
    "models/v5/ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx",
    "models/v5/ch_PP-OCRv5_rec_mobile.onnx",
    "models/v5/ppocrv5_dict.txt",
    "models/corrector/macbert4csc_quantized.onnx",
    "models/corrector/vocab.txt",
]
FORBIDDEN_HOST_DLL_PREFIXES = ("Zw", "Zc", "Zd")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--deploy", required=True)
    args = parser.parse_args()

    root = os.path.abspath(args.deploy)
    host_dir = os.path.join(root, "ZwCad2026")
    worker_dir = os.path.join(root, "Worker")
    errors = []

    for name in HOST_FILES:
        path = os.path.join(host_dir, name)
        if not os.path.isfile(path):
            errors.append("missing host file: " + path)

    for name in WORKER_FILES:
        path = os.path.join(worker_dir, name)
        if not os.path.isfile(path):
            errors.append("missing worker file: " + path)

    for name in MODEL_FILES:
        path = os.path.join(worker_dir, name)
        if not os.path.isfile(path):
            errors.append("missing OCR model file: " + path)
        elif os.path.getsize(path) < 1024:
            errors.append("OCR model file looks truncated: " + path)

    worker_exe = os.path.join(worker_dir, "OcrCad.Worker.exe")
    if os.path.isfile(worker_exe):
        expected = os.path.abspath(os.path.join(host_dir, "..", "Worker", "OcrCad.Worker.exe"))
        if os.path.normcase(expected) != os.path.normcase(os.path.abspath(worker_exe)):
            errors.append("worker exe is not resolvable from the adapter directory")

    if os.path.isdir(host_dir):
        for name in os.listdir(host_dir):
            if name.endswith(".dll") and name.startswith(FORBIDDEN_HOST_DLL_PREFIXES):
                errors.append("host DLL must not be copied into deploy: " + name)

    if errors:
        for item in errors:
            print("FAIL " + item)
        return 1

    print("OK deploy verified: " + root)
    print("   host:   " + host_dir)
    print("   worker: " + worker_dir)
    return 0


if __name__ == "__main__":
    sys.exit(main())
