#!/usr/bin/env python3
"""Reads the tree of AdapterCheck as a screen reader on Linux does, and presses its button.

Needs the packages dbus, at-spi2-core, python3-gi and gir1.2-atspi-2.0 of Debian or Ubuntu,
or dbus, at-spi2-core, py3-gobject3 and gsettings-desktop-schemas of Alpine:

    dbus-run-session -- python3 screen-reader.py dotnet XenoAtom.Interop.accesskit.AdapterCheck.dll
"""
import subprocess
import sys
import time

import gi

gi.require_version("Atspi", "2.0")
from gi.repository import Atspi, Gio, GLib


def find_button(name):
    """Waits for the button, because the adapter has threads of its own."""
    end = time.monotonic() + 20
    while time.monotonic() < end:
        nodes = [Atspi.get_desktop(0)]
        while nodes:
            node = nodes.pop()
            try:
                node.clear_cache()
                if node.get_role() == Atspi.Role.PUSH_BUTTON and node.get_name() == name:
                    return node
                nodes += [child for i in range(node.get_child_count()) if (child := node.get_child_at_index(i))]
            except GLib.Error:
                pass  # The node is gone
        time.sleep(0.1)
    sys.exit(f"There is no button {name}")


# AccessKit gives nothing to AT-SPI before a screen reader says that it is there
bus = Gio.bus_get_sync(Gio.BusType.SESSION)
bus.call_sync("org.a11y.Bus", "/org/a11y/bus", "org.freedesktop.DBus.Properties", "Set",
              GLib.Variant("(ssv)", ("org.a11y.Status", "ScreenReaderEnabled", GLib.Variant("b", True))), None, 0, -1, None)

program = subprocess.Popen([*sys.argv[1:], "--screen-reader"])
for name in ("Save", "Saved"):
    button = find_button(name)
    box = button.get_component_iface().get_extents(Atspi.CoordType.WINDOW)
    print(f"{button.get_role_name()} '{button.get_name()}' at {box.x},{box.y} with the size {box.width}x{box.height}, action {button.get_action_iface().get_action_name(0)}", flush=True)
    button.get_action_iface().do_action(0)
sys.exit(program.wait(30))
