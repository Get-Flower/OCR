"""Verify command surface parity across ZWCAD adapter, command facade, ribbon and design doc."""

import os
import re
import sys

COMMANDS = ["OCRTEXT", "OCRTEXT_SETTINGS", "OCRTEXT_CLEAN", "OCRTEXT_INFO", "OCRTEXT_RIBBON"]
FACADE_METHODS = ["RunOcrText", "RunSettings", "RunClean", "RunInfo", "RunRibbon"]
RIBBON_ACTIONS = {
    "Recognize": "Commands.RunOcrTextSafe",
    "Settings": "Commands.RunSettingsSafe",
    "Clean": "Commands.RunCleanDialogSafe",
}
DIALOG_FILES = ["SettingsWindow.cs", "CleanWindow.cs", "CommandDialogs.cs"]


def read(path):
    with open(path, "r", encoding="utf-8") as handle:
        return handle.read()


def main():
    root = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
    errors = []

    commands_cs = read(os.path.join(root, "src", "Hosts", "OcrCad.Host.ZwCad", "Commands.cs"))
    for name in COMMANDS:
        if 'CommandMethod("%s")' % name not in commands_cs:
            errors.append("ZWCAD Commands.cs missing [CommandMethod(\"%s\")]" % name)

    facade = read(os.path.join(root, "src", "HostBridge", "CommandFacade.cs"))
    for method in FACADE_METHODS:
        if "public static void %s(" % method not in facade:
            errors.append("CommandFacade missing method %s" % method)

    ribbon = read(os.path.join(root, "src", "Hosts", "OcrCad.Host.ZwCad", "ZwRibbonAdapter.cs"))
    for name, symbol in RIBBON_ACTIONS.items():
        if symbol not in ribbon:
            errors.append("ZwRibbonAdapter missing button for %s (%s)" % (name, symbol))
    if "RunInfoSafe" in ribbon:
        errors.append("ZwRibbonAdapter still exposes the removed Info button")
    if "OcrCommandHandler" not in ribbon:
        errors.append("ZwRibbonAdapter missing ICommand command handler")
    if "internal static void RunCleanDialogSafe" not in commands_cs:
        errors.append("Commands.cs must keep the ribbon clean dialog entry RunCleanDialogSafe")

    for dialog in DIALOG_FILES:
        path = os.path.join(root, "src", "Hosts", "OcrCad.Host.ZwCad", "Ui", dialog)
        if not os.path.isfile(path):
            errors.append("ZWCAD dialog missing: " + dialog)
    if "CommandDialogs.ShowSettings" not in commands_cs:
        errors.append("Commands.cs must route OCRTEXT_SETTINGS through CommandDialogs.ShowSettings")
    if "CommandDialogs.ShowClean" not in commands_cs:
        errors.append("Commands.cs must route OCRTEXT_CLEAN through CommandDialogs.ShowClean")

    template = read(os.path.join(root, "src", "Hosts", "OcrCad.Host.Template", "TemplateAdapter.cs"))
    for name in COMMANDS:
        if '"%s"' % name not in template:
            errors.append("Template command list missing %s" % name)

    design = read(os.path.join(root, "docs", "DESIGN.md"))
    command_line = ""
    for line in design.splitlines():
        if line.startswith("- Commands (identical on every host):"):
            command_line = line
            break
    for name in COMMANDS:
        if name not in command_line:
            errors.append("DESIGN.md command list missing %s" % name)

    if errors:
        for item in errors:
            print("FAIL " + item)
        return 1

    print("OK command parity verified: " + ", ".join(COMMANDS))
    return 0


if __name__ == "__main__":
    sys.exit(main())
