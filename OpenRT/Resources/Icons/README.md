# OpenRT icons

`openrt.svg` is the logo. `openrt-small.svg` is its drawing for 32 px and below, with heavier lines and fewer details.

The other files here are rendered from those two and checked in, so a build needs no image tool:

| File | Used by |
|---|---|
| `hicolor/<size>x<size>/apps/openrt.png` | Linux icon theme; the 256 px one is also the window's own picture |
| `openrt.ico` | `OpenRT.exe` on Windows (`ApplicationIcon`) |
| `openrt.icns` | `OpenRT.app` on a Mac |

## Making them again

After changing an SVG, run this from the repository root. It needs `rsvg-convert` (librsvg) and Python with Pillow.

```sh
cd OpenRT/Resources/Icons
work=$(mktemp -d)
for size in 16 20 22 24 32 40 48 64 128 256 512 1024; do
  if [ "$size" -le 32 ]; then source=openrt-small.svg; else source=openrt.svg; fi
  rsvg-convert -w "$size" -h "$size" "$source" -o "$work/$size.png"
done
for size in 16 22 24 32 48 64 128 256; do
  mkdir -p "hicolor/${size}x${size}/apps"
  cp "$work/$size.png" "hicolor/${size}x${size}/apps/openrt.png"
done
python3 - "$work" <<'EOF'
import sys
from PIL import Image

def pictures(sizes):
    return [Image.open(f"{sys.argv[1]}/{size}.png").convert("RGBA") for size in sizes]

sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
windows = pictures(sizes)
windows[-1].save("openrt.ico", sizes=[(size, size) for size in sizes], append_images=windows[:-1])
mac = pictures([32, 64, 128, 256, 512, 1024])
mac[-1].save("openrt.icns", append_images=mac[:-1])
EOF
rm -rf "$work"
```
