#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
out=build/samples
mkdir -p "$out"
g++ -std=c++17 -O3 tools/samples/render.cpp -o "$out/render"

for spec in 0:Moonlake 1:Sunset 2:Tokyo 3:Depths 4:Forest 5:Mars 6:Lighthouse 7:Aurora 8:Temple; do
    i=${spec%:*}
    src=docs/design/prototype/gallery.png
    crop="432:242:$((5 + i%4*443)):$((26 + i/4*296))"
    if [[ "$i" == 0 ]]; then
        src=docs/design/editor.png
        crop=858:482:324:178
    fi
    echo "Rendering ${spec#*:}"
    ffmpeg -v error -threads 1 -i "$src" -vf "crop=$crop,scale=1280:720:flags=lanczos" \
        -pix_fmt rgb24 -f rawvideo - | "$out/render" "$i" | \
        ffmpeg -y -v error -f rawvideo -pixel_format rgb24 -video_size 1280x720 -framerate 24 -i - \
            -an -c:v libx264 -threads 2 -preset veryfast -crf 20 -pix_fmt yuv420p -g 96 \
            -movflags +faststart "$out/${spec#*:}.mp4"
done
