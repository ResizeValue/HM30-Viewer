#!/bin/sh
set -eu
./configure --arch=x86_64 --target-os=mingw32 --enable-cross-compile --cross-prefix=x86_64-w64-mingw32- --disable-autodetect --disable-debug --disable-doc --disable-everything --disable-ffplay --disable-ffprobe --disable-avdevice --disable-hwaccels --disable-encoders --enable-encoder=bmp --enable-muxer=image2pipe --enable-demuxer=rtsp,sdp,rtp,h264,hevc --enable-decoder=h264,hevc,mjpeg --enable-parser=h264,hevc,mjpeg --enable-protocol=tcp,udp,rtp,pipe --enable-filter=scale,format,buffer,buffersink,null,fps --extra-ldflags=-static
make -j8 ffmpeg.exe