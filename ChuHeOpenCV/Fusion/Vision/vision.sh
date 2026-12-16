#!/bin/sh
set -eu
cd /opt/chuhe
export OPENBLAS_NUM_THREADS=1
export LD_LIBRARY_PATH=/cv/usr/lib:/cv/usr/lib/openblas:/cv/lib
case "$1" in
 cvsetup)
    uname -m
    df -h /
    mkdir -p /cv/packages
    tar -xf /dev/vdb -C /cv/packages
    for file in /cv/packages/*.apk; do
        apk verify "$file"
        tar -xzf "$file" -C /cv
        echo OK "$file"
    done
    test -e /cv/usr/lib/libopencv_core.so.413
    test -e /cv/usr/lib/libopencv_imgproc.so.413
    test -e /cv/usr/include/opencv4/opencv2/core.hpp
    echo CV_SETUP_OK
    ;;
 cvbuild)
    uname -m
    g++ -O2 -ffp-contract=off -std=c++17 -Wall -Wextra -I/cv/usr/include/opencv4 vision.cpp -o /cv/vision.new -L/cv/usr/lib -Wl,-rpath-link,/cv/usr/lib -Wl,-rpath-link,/cv/usr/lib/openblas -lopencv_imgproc -lopencv_core
    /cv/vision.new --test
    mv /cv/vision.new /cv/vision
    echo CV_BUILD_OK
    ;;
 cvreplay) /cv/vision ;;
 cvtest) /cv/vision --test ;;
 drivecar-cv|drivecar-cv-crc|drivecar-cv-plan|drivecar-cv-mission|drivecar-cv-pose|drivecar-cv-delay)
    # Both processes share a serial console. Keep servo feedback live and
    # drain the vision/plan records only after the servo stops writing.
    # Runtime boots use a disposable disk snapshot.
    report=$(mktemp /tmp/chuhe-vision.XXXXXX)
    /cv/vision "$1" >"$report" 2>&1 &
    pid=$!
    rc=0
    /car drive || rc=$?
    if [ "$rc" -eq 0 ]; then wait "$pid" || rc=$?; fi
    cat "$report"
    exit "$rc"
    ;;
esac
