#!/usr/bin/env sh
# Puts Blender on a Linux machine with no Blender, such as a cloud session, so the build-prop
# instruction works there (Blender/README.md). Run from anywhere:  sh scripts/get-blender.sh
#
# Downloads the official Linux build from blender.org, checks it against Blender's published
# checksums, and unpacks it into ~/.local/blender, where aRigStudio looks for it. Running it
# again does nothing once that version is there. Blender is GPL software and stays outside
# this repository.
set -eu

VERSION=${BLENDER_VERSION:-5.2.6}
SERIES=${VERSION%.*}
DEST=${BLENDER_HOME:-$HOME/.local/blender}
BASE=https://download.blender.org/release/Blender$SERIES
FILE=blender-$VERSION-linux-x64.tar.xz

if [ -x "$DEST/blender" ] && "$DEST/blender" --version 2>/dev/null | grep -q "Blender $VERSION"; then
    echo "Blender $VERSION is already in $DEST."
    exit 0
fi

WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT
echo "Downloading $FILE from blender.org..."
curl -fsSL --retry 3 -o "$WORK/$FILE" "$BASE/$FILE"
curl -fsSL --retry 3 -o "$WORK/sums" "$BASE/blender-$VERSION.sha256"
(cd "$WORK" && grep " $FILE\$" sums | sha256sum -c -)

rm -rf "$DEST"
mkdir -p "$DEST"
tar -xJf "$WORK/$FILE" -C "$DEST" --strip-components=1

# Even with no window, Blender loads a few desktop libraries that slim servers leave out.
if ! "$DEST/blender" --version >/dev/null 2>&1 && command -v apt-get >/dev/null 2>&1; then
    SUDO=""
    [ "$(id -u)" -eq 0 ] || SUDO="sudo"
    echo "Adding the libraries Blender needs..."
    $SUDO apt-get update -qq
    $SUDO apt-get install -y -qq libx11-6 libxi6 libxxf86vm1 libxfixes3 libxrender1 libxkbcommon0 \
        libsm6 libice6 libgl1 libegl1 libglu1-mesa >/dev/null
fi

"$DEST/blender" --version | head -n 1
echo "Blender is ready in $DEST."
