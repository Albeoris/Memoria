import sys
import unicodedata
import xml.etree.ElementTree as ET


# Older Wine Mono mistakes WPF direction reversals for inline objects (#1568).
# Check Unicode bidi classes so unrelated scripts and emoji remain usable.
UNSUPPORTED_BIDI_CLASSES = {
    "R", "AL", "AN",
    "LRE", "RLE", "LRO", "RLO", "PDF", "LRI", "RLI", "FSI", "PDI",
}


def check_value(value, location):
    for char in value:
        if unicodedata.bidirectional(char) in UNSUPPORTED_BIDI_CLASSES or char == "\ufffc":
            print(f"{location}: U+{ord(char):04X} {unicodedata.name(char, 'unnamed character')} "
                  "can crash text layout under Proton. Use left-to-right catalog text.", file=sys.stderr)
            return False
    return True


def main(path):
    valid = True
    for mod in ET.parse(path).getroot().findall("Mod"):
        mod_name = ascii(mod.findtext("Name") or "<unnamed mod>")
        for field in mod.iter():
            location = f"{path}: mod {mod_name}, <{field.tag}>"
            if field.text:
                valid &= check_value(field.text, location)
            if field.tail:
                valid &= check_value(field.tail, f"{location} (following text)")
            for name, value in field.attrib.items():
                valid &= check_value(value, f"{location} @{name}")
    return 0 if valid else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
