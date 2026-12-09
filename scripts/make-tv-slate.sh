#!/bin/sh
# Renders Jellyfin.Plugin.RomM/Web/tv-slate.mp4 (the Android TV message served by /RomM/Launch). Run it inside the
# jellyfin container (needs jellyfin-ffmpeg and DejaVu fonts), then copy /tmp/tv-slate.mp4 out. Example: copy it into the container with docker cp and run it with sh.
set -eu
cd /tmp
printf '%s' 'Games play in the TV web browser' > l1.txt
printf '%s' 'Open this Jellyfin server in the TV browser: Chrome, TV Bro or Silk' > l2.txt
printf '%s' 'Pair your controller to the TV. Hold Select + Start to save and exit.' > l3.txt
F=/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf
B=/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf
[ -f "$B" ] || B="$F"
VF="drawtext=fontfile=$B:textfile=/tmp/l1.txt:fontcolor=0xF2A93B:fontsize=52:x=(w-text_w)/2:y=230"
VF="$VF,drawtext=fontfile=$F:textfile=/tmp/l2.txt:fontcolor=white:fontsize=34:x=(w-text_w)/2:y=330"
VF="$VF,drawtext=fontfile=$F:textfile=/tmp/l3.txt:fontcolor=0xDCEBF8:fontsize=28:x=(w-text_w)/2:y=410"
/usr/lib/jellyfin-ffmpeg/ffmpeg -hide_banner -loglevel error -y \
  -f lavfi -i color=c=0x0F2440:s=1280x720:r=10:d=12 -f lavfi -i anullsrc=r=48000:cl=stereo -t 12 \
  -vf "$VF" -c:v libx264 -profile:v baseline -pix_fmt yuv420p -crf 30 -c:a aac -b:a 32k -shortest -movflags +faststart /tmp/tv-slate.mp4
rm -f l1.txt l2.txt l3.txt
/usr/lib/jellyfin-ffmpeg/ffprobe -v error -show_entries format=duration,size:stream=codec_name,width,height -of compact /tmp/tv-slate.mp4
