"""The phone sends Windows virtual-key codes (the protocol started on Windows). These map them, and
plain text, to Linux key codes on a US layout."""

KEY_LEFTSHIFT, KEY_LEFTCTRL, KEY_LEFTALT, KEY_LEFTMETA = 42, 29, 56, 125
KEY_ENTER, KEY_TAB, KEY_BACKSPACE, KEY_SPACE, KEY_V = 28, 15, 14, 57, 47
KEY_1 = 2

_LETTERS = dict(zip("qwertyuiop", range(16, 26))) | dict(zip("asdfghjkl", range(30, 39))) | dict(zip("zxcvbnm", range(44, 51)))
_DIGITS = {str(d): (11 if d == 0 else d + 1) for d in range(10)}

VK = {
    0x08: KEY_BACKSPACE, 0x09: KEY_TAB, 0x0D: KEY_ENTER, 0x10: KEY_LEFTSHIFT, 0x11: KEY_LEFTCTRL, 0x12: KEY_LEFTALT,
    0x13: 119, 0x14: 58, 0x1B: 1, 0x20: KEY_SPACE,
    0x21: 104, 0x22: 109, 0x23: 107, 0x24: 102, 0x25: 105, 0x26: 103, 0x27: 106, 0x28: 108,
    0x2C: 99, 0x2D: 110, 0x2E: 111,
    0x5B: KEY_LEFTMETA, 0x5C: 126, 0x5D: 127,
    0xA0: KEY_LEFTSHIFT, 0xA1: 54, 0xA2: KEY_LEFTCTRL, 0xA3: 97, 0xA4: KEY_LEFTALT, 0xA5: 100,
    0xAD: 113, 0xAE: 114, 0xAF: 115, 0xB0: 163, 0xB1: 165, 0xB2: 166, 0xB3: 164,
    0xBA: 39, 0xBB: 13, 0xBC: 51, 0xBD: 12, 0xBE: 52, 0xBF: 53, 0xC0: 41, 0xDB: 26, 0xDC: 43, 0xDD: 27, 0xDE: 40,
}
for _c, _k in _LETTERS.items():
    VK[ord(_c.upper())] = _k
for _c, _k in _DIGITS.items():
    VK[ord(_c)] = _k
for _i in range(10):
    VK[0x70 + _i] = 59 + _i          # F1-F10
VK[0x7A], VK[0x7B] = 87, 88           # F11, F12
for _i in range(12):
    VK[0x7C + _i] = 183 + _i          # F13-F24

# character -> (key, shift)
CHAR = {" ": (KEY_SPACE, False), "\n": (KEY_ENTER, False), "\r": (KEY_ENTER, False), "\t": (KEY_TAB, False)}
for _c, _k in _LETTERS.items():
    CHAR[_c] = (_k, False)
    CHAR[_c.upper()] = (_k, True)
for _c, _k in _DIGITS.items():
    CHAR[_c] = (_k, False)
for _c, _d in zip("!@#$%^&*()", "1234567890"):
    CHAR[_c] = (_DIGITS[_d], True)
for _plain, _shifted, _k in [("-", "_", 12), ("=", "+", 13), ("[", "{", 26), ("]", "}", 27), ("\\", "|", 43),
                              (";", ":", 39), ("'", '"', 40), ("`", "~", 41), (",", "<", 51), (".", ">", 52), ("/", "?", 53)]:
    CHAR[_plain] = (_k, False)
    CHAR[_shifted] = (_k, True)

# iPhone "smart punctuation" and friends, so they still type on a US keyboard.
_SMART = str.maketrans({"‘": "'", "’": "'", "‚": "'", "“": '"', "”": '"', "„": '"',
                        "–": "-", "—": "-", "−": "-", " ": " ", "…": "..."})


def normalize(text):
    return text.translate(_SMART)


NAMES = {"ctrl": KEY_LEFTCTRL, "control": KEY_LEFTCTRL, "alt": KEY_LEFTALT, "shift": KEY_LEFTSHIFT,
         "super": KEY_LEFTMETA, "meta": KEY_LEFTMETA, "win": KEY_LEFTMETA, "tab": KEY_TAB, "enter": KEY_ENTER,
         "esc": 1, "escape": 1, "space": KEY_SPACE, "backspace": KEY_BACKSPACE, "print": 99, "printscreen": 99}


def combo(text):
    """'Ctrl+1' -> [29, 2]."""
    out = []
    for part in text.split("+"):
        p = part.strip().lower()
        if p in NAMES:
            out.append(NAMES[p])
        elif p in CHAR and len(p) == 1:
            out.append(CHAR[p][0])
        else:
            raise ValueError(f"unknown key {part!r}")
    return out
