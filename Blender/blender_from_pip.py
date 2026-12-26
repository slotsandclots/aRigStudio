#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 the aRigStudio authors.
#
# Stands in for the Blender program on a Linux or Mac machine that only has Blender's Python
# module, such as a build server or a cloud machine:
#
#   python3 -m pip install bpy
#   export ARIGSTUDIO_BLENDER=/path/to/arigstudio/Blender/blender_from_pip.py
#   export ARIGSTUDIO_SAMPLES=24      (without a graphics card, or pictures take minutes)
#
# Each version of bpy works with one version of Python; pip says so when they don't match. It takes
# the same settings aRigStudio gives the real program, runs the script named after --python with no
# window, and ends with the same exit codes. On Windows install Blender itself.

import os
import runpy
import sys
import traceback


def leave(code):
    # Pictures and exports print from inside Blender too, and a program reading this one must get
    # every line, the ARIG-ERROR one above all.
    sys.stdout.flush()
    sys.stderr.flush()
    sys.exit(code)


def main():
    given = sys.argv[1:]
    split = given.index("--") if "--" in given else len(given)
    own, rest = given[:split], given[split:]

    def after(option):
        place = own.index(option) + 1 if option in own else len(own)
        return own[place] if place < len(own) else None

    try:
        import bpy
    except ImportError as problem:
        print(f"Blender's Python module can't be loaded by {sys.executable} ({problem}). "
              "Install it with: python3 -m pip install bpy", file=sys.stderr)
        leave(1)
    if "--version" in own or "-v" in own:
        print("Blender " + bpy.app.version_string)
        leave(0)
    script = after("--python") or after("-P")
    if script is None:
        print("Name a script to run, like this: blender_from_pip.py --background --python script.py -- its settings", file=sys.stderr)
        leave(1)
    if not os.path.isfile(script):
        print(f"There is no script at {script}.", file=sys.stderr)
        leave(1)

    # The module starts with its own idea of a scene; the program starts with the factory one.
    bpy.ops.wm.read_factory_settings()
    sys.argv = ["blender", *own, *rest]
    try:
        runpy.run_path(script, run_name="__main__")
    except SystemExit as end:
        if end.code is None or isinstance(end.code, int):
            leave(end.code or 0)
        print(end.code, file=sys.stderr)
        leave(1)
    except BaseException:
        traceback.print_exc()
        # Like the program, a script that breaks only counts as a failure when this was asked for.
        code = after("--python-exit-code")
        leave(int(code) if code else 0)
    leave(0)


if __name__ == "__main__":
    main()
