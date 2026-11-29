"""Virtual input devices through Linux uinput: the kernel sees them as real USB devices, so they work
in Game Mode (gamescope), Desktop Mode (KDE), and in games. Standard library only."""

import fcntl
import os
import struct
import time

EV_SYN, EV_KEY, EV_REL, EV_ABS = 0, 1, 2, 3
SYN_REPORT = 0

REL_X, REL_Y, REL_HWHEEL, REL_WHEEL, REL_WHEEL_HI_RES, REL_HWHEEL_HI_RES = 0, 1, 6, 8, 0x0B, 0x0C
BTN_LEFT, BTN_RIGHT, BTN_MIDDLE = 0x110, 0x111, 0x112

ABS_X, ABS_Y, ABS_Z, ABS_RX, ABS_RY, ABS_RZ, ABS_HAT0X, ABS_HAT0Y = 0, 1, 2, 3, 4, 5, 0x10, 0x11
BTN_A, BTN_B, BTN_X, BTN_Y = 0x130, 0x131, 0x133, 0x134
BTN_TL, BTN_TR, BTN_SELECT, BTN_START, BTN_MODE, BTN_THUMBL, BTN_THUMBR = 0x136, 0x137, 0x13A, 0x13B, 0x13C, 0x13D, 0x13E

UI_SET_EVBIT, UI_SET_KEYBIT, UI_SET_RELBIT, UI_SET_ABSBIT = 0x40045564, 0x40045565, 0x40045566, 0x40045567
UI_DEV_SETUP, UI_ABS_SETUP, UI_DEV_CREATE, UI_DEV_DESTROY = 0x405C5503, 0x401C5504, 0x5501, 0x5502

BUS_USB = 0x03
_EVENT = struct.Struct("llHHi")   # struct input_event on 64-bit: timeval, type, code, value


class Device:
    def __init__(self, name, vendor, product, version=1, keys=(), rels=(), absinfo=None):
        self.fd = os.open("/dev/uinput", os.O_WRONLY | os.O_NONBLOCK)
        try:
            if keys:
                fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_KEY)
                for k in keys:
                    fcntl.ioctl(self.fd, UI_SET_KEYBIT, k)
            if rels:
                fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_REL)
                for r in rels:
                    fcntl.ioctl(self.fd, UI_SET_RELBIT, r)
            if absinfo:
                fcntl.ioctl(self.fd, UI_SET_EVBIT, EV_ABS)
                for code, (lo, hi, fuzz, flat) in absinfo.items():
                    fcntl.ioctl(self.fd, UI_SET_ABSBIT, code)
                    fcntl.ioctl(self.fd, UI_ABS_SETUP, struct.pack("<HHiiiiii", code, 0, 0, lo, hi, fuzz, flat, 0))
            fcntl.ioctl(self.fd, UI_DEV_SETUP,
                        struct.pack("<HHHH80sI", BUS_USB, vendor, product, version, name.encode()[:79], 0))
            fcntl.ioctl(self.fd, UI_DEV_CREATE)
        except Exception:
            os.close(self.fd)
            raise
        self.ready_at = time.monotonic() + 0.15   # the desktop needs a moment to notice a new device

    def emit(self, events):
        """events: list of (type, code, value). Sends them as one report."""
        if not events:
            return
        data = b"".join(_EVENT.pack(0, 0, t, c, v) for t, c, v in events) + _EVENT.pack(0, 0, EV_SYN, SYN_REPORT, 0)
        try:
            os.write(self.fd, data)
        except BlockingIOError:
            pass

    def close(self):
        try:
            fcntl.ioctl(self.fd, UI_DEV_DESTROY)
        except OSError:
            pass
        os.close(self.fd)


def mouse():
    return Device("CouchPad Mouse", 0x1209, 0x7171,
                  keys=(BTN_LEFT, BTN_RIGHT, BTN_MIDDLE),
                  rels=(REL_X, REL_Y, REL_WHEEL, REL_HWHEEL, REL_WHEEL_HI_RES, REL_HWHEEL_HI_RES))


def keyboard():
    keys = list(range(1, 249)) + list(range(0x160, 0x170))
    return Device("CouchPad Keyboard", 0x1209, 0x7172, keys=keys)


STICK = (-32768, 32767, 16, 128)
TRIGGER = (0, 255, 0, 0)
HAT = (-1, 1, 0, 0)


def xbox360():
    """Looks like a wired Xbox 360 controller, which Steam and every game already know."""
    return Device("Microsoft X-Box 360 pad", 0x045E, 0x028E, version=0x0110,
                  keys=(BTN_A, BTN_B, BTN_X, BTN_Y, BTN_TL, BTN_TR, BTN_SELECT, BTN_START, BTN_MODE, BTN_THUMBL, BTN_THUMBR),
                  absinfo={ABS_X: STICK, ABS_Y: STICK, ABS_RX: STICK, ABS_RY: STICK,
                           ABS_Z: TRIGGER, ABS_RZ: TRIGGER, ABS_HAT0X: HAT, ABS_HAT0Y: HAT})
