#!/usr/bin/env python3
"""Taps a visible label on screen, by reading the uiautomator dump."""
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

label = sys.argv[1] if len(sys.argv) > 1 else "عن التطبيق"

subprocess.run(["adb", "shell", "uiautomator", "dump", "/sdcard/ui.xml"])
xml = subprocess.run(["adb", "exec-out", "cat", "/sdcard/ui.xml"],
                     capture_output=True, text=True).stdout
start = xml.find("<")
if start < 0:
    print("no dump")
    raise SystemExit(1)
root = ET.fromstring(xml[start:])
for node in root.iter("node"):
    if (node.get("text") or "").strip() == label:
        b = re.findall(r"\d+", node.get("bounds", ""))
        if len(b) == 4:
            x = (int(b[0]) + int(b[2])) // 2
            y = (int(b[1]) + int(b[3])) // 2
            subprocess.run(["adb", "shell", "input", "tap", str(x), str(y)])
            print("tapped", label, x, y)
            raise SystemExit(0)
print("label not found:", label)
raise SystemExit(1)
