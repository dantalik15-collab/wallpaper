#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
out=build/samples
mkdir -p "$out"
g++ -std=c++17 -O3 tools/samples/render.cpp -o "$out/render"

for spec in 0:Moonlake 1:Sunset 2:Tokyo 3:Depths 4:Forest 5:Mars 6:Lighthouse 7:Aurora 8:Temple; do
    name=${spec#*:}
    src="tools/samples/art/$name.png"
    echo "Rendering $name"
    ffmpeg -v error -threads 1 -i "$src" \
        -vf "scale=1920:1080:force_original_aspect_ratio=increase:flags=lanczos,crop=1920:1080" \
        -pix_fmt rgb24 -f rawvideo - | "$out/render" "${spec%:*}" | \
        ffmpeg -y -v error -f rawvideo -pixel_format rgb24 -video_size 1920x1080 -framerate 24 -i - \
            -vf "scale=out_color_matrix=bt709" -colorspace bt709 -color_trc bt709 -color_primaries bt709 \
            -an -c:v libx264 -threads 2 -preset veryfast -crf 16 -pix_fmt yuv420p -g 96 \
            -movflags +faststart "$out/$name.mp4"
done
