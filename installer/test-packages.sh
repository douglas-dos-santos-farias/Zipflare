#!/usr/bin/env bash
# Installs, runs and removes the packages in clean containers, all at once.
#   installer/test-packages.sh <folder with one .deb and one .rpm> <version>
set -euo pipefail

inside() {
    local version=$1 lib icu_before missing=0
    has() { ldconfig -p | grep -F "$1" > /dev/null; }
    # The Fedora image may come without su and useradd.
    if command -v dnf > /dev/null; then dnf install -y -q util-linux shadow-utils > /dev/null; fi
    # Someone who already chose another program for .zip.
    useradd -m someone
    mkdir -p /home/someone/.config
    printf '[Default Applications]\napplication/zip=other.desktop\n' > /home/someone/.config/mimeapps.list
    chown -R someone /home/someone
    mkdir -p /usr/share/applications
    printf '[Desktop Entry]\nType=Application\nName=Other\nExec=true %%F\nMimeType=application/zip;\n' > /usr/share/applications/other.desktop
    icu_before=$(ldconfig -p | grep -c libicuuc || true)

    if command -v apt-get > /dev/null; then
        export DEBIAN_FRONTEND=noninteractive
        # What is required must be enough: the recommended packages also bring ICU.
        install() { apt-get install -y -qq --no-install-recommends "$@" > /dev/null; }
        remove() { apt-get remove -y -qq zipflare > /dev/null; }
        apt-get update -qq
        install /packages/*.deb
        display=(xvfb xauth desktop-file-utils xdg-utils)

        # 1.0.0-rc.1 must be older than 1.0.0, or the final version would not be an upgrade.
        if [[ $version == *-* ]]; then
            dpkg --compare-versions "$(dpkg-query -W -f '${Version}' zipflare)" lt "${version%%-*}"
            echo "ok: older than ${version%%-*}"
        fi
    else
        install() { dnf install -y -q "$@" > /dev/null; }
        remove() { dnf remove -y -q zipflare > /dev/null; }
        install /packages/*.rpm
        display=(xorg-x11-server-Xvfb desktop-file-utils xdg-utils)
    fi
    echo 'ok: installs'

    [[ $(zipflare --version) == "$version"* ]]
    echo "ok: zipflare --version says $version"

    # Before the virtual display, which would bring the same libraries and hide a forgotten one.
    for lib in libX11.so.6 libICE.so.6 libSM.so.6 libXext.so.6 libXi.so.6 libXrandr.so.2 libXcursor.so.1 libfontconfig.so.1; do
        has "$lib" || { echo "missing: $lib"; missing=1; }
    done
    ((missing == 0))
    if ((icu_before == 0)) && has libicuuc; then echo 'unexpected: ICU'; return 1; fi
    echo 'ok: the package brings what the window loads, and no ICU'

    install "${display[@]}"
    desktop-file-validate /usr/share/applications/zipflare.desktop
    echo 'ok: the menu entry is valid'

    default() { su someone -c 'xdg-mime query default application/zip'; }
    [[ $(default) == other.desktop ]] || { echo "the default changed to: $(default)"; return 1; }
    su someone -c 'xdg-mime default zipflare.desktop application/zip'
    [[ $(default) == zipflare.desktop ]] || { echo "the default is: $(default)"; return 1; }
    echo 'ok: the default for .zip only changes when asked'

    zipflare compress /usr/share/applications/zipflare.desktop -o /tmp/a.zip > /dev/null

    # 124: still open when the time was up.
    local code=0
    xvfb-run -a timeout 8 zipflare-gui /tmp/a.zip || code=$?
    ((code == 124)) || { echo "the window exited with code $code"; return 1; }
    echo 'ok: the window opens and stays open'

    remove
    local path
    for path in /usr/bin/zipflare /usr/bin/zipflare-gui /usr/lib/zipflare /usr/share/doc/zipflare /usr/share/applications/zipflare.desktop; do
        [[ ! -e $path && ! -L $path ]] || { echo "left behind: $path"; return 1; }
    done
    echo 'ok: nothing is left'
}

if [[ ${1:-} == --inside ]]; then
    inside "$2"
    exit
fi

packages=$(realpath "$1")
version=$2
script=$(realpath "$0")
# Git Bash on Windows: give Docker Windows paths, and leave those of the container alone.
if command -v cygpath > /dev/null; then
    packages=$(cygpath -m "$packages")
    script=$(cygpath -m "$script")
    export MSYS_NO_PATHCONV=1
fi
logs=$(mktemp -d)
declare -A running
for image in ubuntu:22.04 debian:12 fedora:latest rockylinux:9; do
    docker run --rm -v "$packages:/packages:ro" -v "$script:/test.sh:ro" "$image" bash /test.sh --inside "$version" > "$logs/$image" 2>&1 &
    running[$image]=$!
done

failed=0
for image in "${!running[@]}"; do
    result=passed
    wait "${running[$image]}" || { result=FAILED; failed=1; }
    echo "== $image: $result"
    cat "$logs/$image"
done
exit "$failed"
