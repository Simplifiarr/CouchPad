"""Turns CouchPad's input frames (m s c d u t b kd ku k g) into uinput events."""

from . import keys, uinput
from .uinput import EV_ABS, EV_KEY, EV_REL

_BUTTONS = {"l": uinput.BTN_LEFT, "r": uinput.BTN_RIGHT, "m": uinput.BTN_MIDDLE}


class Input:
    """One virtual mouse and one virtual keyboard, shared by every phone."""

    def __init__(self, log):
        self.log = log
        self.mouse = self.kbd = None
        self.error = None
        self.wheel = [0, 0]   # leftover hi-res wheel units toward a whole notch (vertical, horizontal)
        try:
            self.mouse = uinput.mouse()
            self.kbd = uinput.keyboard()
        except OSError as e:
            self.error = f"Can't open /dev/uinput ({e.strerror})"
            log.error(self.error)

    def close(self):
        for d in (self.mouse, self.kbd):
            if d:
                d.close()
        self.mouse = self.kbd = None

    # ---------- mouse ----------
    def move(self, dx, dy):
        if self.mouse:
            self.mouse.emit([(EV_REL, uinput.REL_X, dx), (EV_REL, uinput.REL_Y, dy)])

    def scroll(self, v, h):
        """Wheel units like Windows: 120 is one notch, positive vertical is up."""
        if not self.mouse:
            return
        ev = []
        for i, (amount, hi, lo, sign) in enumerate([(v, uinput.REL_WHEEL_HI_RES, uinput.REL_WHEEL, 1),
                                                    (h, uinput.REL_HWHEEL_HI_RES, uinput.REL_HWHEEL, 1)]):
            if not amount:
                continue
            ev.append((EV_REL, hi, amount * sign))
            self.wheel[i] += amount
            notches = int(self.wheel[i] / 120)
            if notches:
                self.wheel[i] -= notches * 120
                ev.append((EV_REL, lo, notches * sign))
        self.mouse.emit(ev)

    def button(self, b, down):
        if self.mouse and b in _BUTTONS:
            self.mouse.emit([(EV_KEY, _BUTTONS[b], 1 if down else 0)])

    def click(self, b):
        self.button(b, True)
        self.button(b, False)

    # ---------- keyboard ----------
    def key(self, code, down):
        if self.kbd:
            self.kbd.emit([(EV_KEY, code, 1 if down else 0)])

    def tap(self, code, times=1):
        if self.kbd:
            for _ in range(times):
                self.kbd.emit([(EV_KEY, code, 1)])
                self.kbd.emit([(EV_KEY, code, 0)])

    def combo(self, codes):
        for c in codes:
            self.key(c, True)
        for c in reversed(codes):
            self.key(c, False)

    def type_text(self, text, shift_held=False):
        """Types what a US keyboard can. Returns the characters it couldn't type, in order, as runs."""
        missed, run = [], ""
        for ch in keys.normalize(text):
            k = keys.CHAR.get(ch)
            if k is None:
                run += ch
                continue
            if run:
                missed.append(run)
                run = ""
            code, shift = k
            if shift and not shift_held:
                self.key(keys.KEY_LEFTSHIFT, True)
            self.tap(code)
            if shift and not shift_held:
                self.key(keys.KEY_LEFTSHIFT, False)
        if run:
            missed.append(run)
        return missed


class Gamepad:
    """A virtual Xbox 360 controller for one phone (player 2, 3...)."""

    _BITS = [(0x0010, uinput.BTN_START), (0x0020, uinput.BTN_SELECT), (0x0040, uinput.BTN_THUMBL),
             (0x0080, uinput.BTN_THUMBR), (0x0100, uinput.BTN_TL), (0x0200, uinput.BTN_TR), (0x0400, uinput.BTN_MODE),
             (0x1000, uinput.BTN_A), (0x2000, uinput.BTN_B), (0x4000, uinput.BTN_X), (0x8000, uinput.BTN_Y)]

    def __init__(self):
        self.dev = uinput.xbox360()

    def set(self, p):
        """p = [buttons, lx, ly, rx, ry, lt, rt] with XInput conventions (stick up is positive)."""
        b = int(p[0])
        s = lambda v: max(-32768, min(32767, int(v)))
        t = lambda v: max(0, min(255, int(v)))
        ev = [(EV_KEY, code, 1 if b & bit else 0) for bit, code in self._BITS]
        ev += [(EV_ABS, uinput.ABS_HAT0X, (1 if b & 8 else 0) - (1 if b & 4 else 0)),
               (EV_ABS, uinput.ABS_HAT0Y, (1 if b & 2 else 0) - (1 if b & 1 else 0)),
               (EV_ABS, uinput.ABS_X, s(p[1])), (EV_ABS, uinput.ABS_Y, s(-int(p[2]))),
               (EV_ABS, uinput.ABS_RX, s(p[3])), (EV_ABS, uinput.ABS_RY, s(-int(p[4]))),
               (EV_ABS, uinput.ABS_Z, t(p[5])), (EV_ABS, uinput.ABS_RZ, t(p[6]))]
        self.dev.emit(ev)

    def close(self):
        self.dev.close()
