#!/bin/sh
# SLANG-compiler setup (Linux / macOS)
#
# Downloads the external tools that are not in the release zip, into tools/ and images/
# next to this script (the extracted zip folder, or the repo root):
#   required  : NDC, HuDisk (.NET, ASCII-writable fork), AILZ80ASM (the assembler)
#   optional  : S-OS boot disk (images/templates/SOSPROG.D88; needs mono to make)
#               pseudo DOS for MSX 0.16 disk (images/dosformsx.dsk)
# The MSX ROM disk tools (tools/romdisk/) are bundled and are not downloaded here.
#
# Usage: ./setupenv.sh [mac|linux]      (omit to detect from uname)
# Run this BEFORE ./install.sh (install copies tools/ and images/ from this folder).
#
# POSIX sh (works with dash). Needs curl, unzip and tar. mono is only needed for the
# S-OS disk; without it, that step is skipped.
# On Linux / WSL, mono may lack the CP932 code page that HuDisk needs
# ("Encoding 932 data could not be found"): install libmono-i18n4.0-all (Debian/Ubuntu).

# Work next to this script, wherever it is run from
cd "$(dirname "$0")" || exit 1
CURPATH=$(pwd)/
TOOLPATH=${CURPATH}tools/

Usage() {
  echo "SLANG-compiler setup"
  echo "  ./setupenv.sh [mac|linux]   (omit to detect from uname)"
}

TARGETENV=$1
if [ -z "$TARGETENV" ]; then
  case "$(uname -s)" in
    Darwin) TARGETENV=mac ;;
    Linux)  TARGETENV=linux ;;
    *) echo "Error: unsupported OS: $(uname -s) (use setupenv.bat on Windows)"; Usage; exit 1 ;;
  esac
fi
case "$TARGETENV" in
  mac|linux) ;;
  *) Usage; exit 1 ;;
esac

Fail() {
  echo
  echo "Error: $1"
  echo "setupenv stopped. Fix the problem above and run setupenv again."
  cd "$CURPATH" && rm -rf temp
  exit 1
}

NeedCmd() {
  command -v "$1" > /dev/null 2>&1 || Fail "$1 is not installed. Install $1 and run setupenv again."
}

DONE=""
SKIPPED=""
Done() { DONE="$DONE
  - $1"; }
Skip() {
  echo "Warning: $1"
  SKIPPED="$SKIPPED
  - $1"
}

NeedCmd curl
NeedCmd unzip
NeedCmd tar
if command -v mono > /dev/null 2>&1; then HAVE_MONO=1; else HAVE_MONO=0; fi

mkdir -p images/templates tools temp || Fail "could not make tools/, images/ or temp/ in $CURPATH"
cd temp || Fail "could not enter $CURPATH/temp"

# ---- NDC (required: disk images for lsx / x1 / msx) ----
if [ "$TARGETENV" = "mac" ]; then
  DLPATH=https://euee.web.fc2.com/tool/ndcm0a08arm.tgz
else
  DLPATH=https://euee.web.fc2.com/tool/ndcl0a08x64.tgz
fi
FILENAME=${DLPATH##*/}
curl -fsSL "$DLPATH" -o "$FILENAME" || Fail "could not download NDC ($DLPATH)"
tar zxf "$FILENAME" || Fail "could not extract $FILENAME"
mv ndc ndcmsg.txt "$TOOLPATH" || Fail "could not put NDC in $TOOLPATH"
rm -f "$FILENAME"
Done "NDC -> tools/ndc"

# ---- HuDisk (required: S-OS / HuBASIC disks; ASCII-writable fork) ----
curl -fsSL https://github.com/ho-ogino/HuDisk/raw/feature/write-ascii-mode/HuDisk.exe -o HuDisk.exe \
  || Fail "could not download HuDisk.exe"
mv HuDisk.exe "$TOOLPATH" || Fail "could not put HuDisk.exe in $TOOLPATH"
Done "HuDisk -> tools/HuDisk.exe"

# ---- AILZ80ASM (required: the assembler) ----
if [ "$TARGETENV" = "mac" ]; then
  DLPATH=https://github.com/AILight/AILZ80ASM/releases/download/v1.0.31/AILZ80ASM.osx-x64.v1.0.31.zip
else
  DLPATH=https://github.com/AILight/AILZ80ASM/releases/download/v1.0.31/AILZ80ASM.linux-x64.v1.0.31.zip
fi
FILENAME=${DLPATH##*/}
curl -fsSL "$DLPATH" -o "$FILENAME" || Fail "could not download AILZ80ASM ($DLPATH)"
unzip -qo "$FILENAME" || Fail "could not extract $FILENAME"
chmod +x AILZ80ASM
mv AILZ80ASM "$TOOLPATH" || Fail "could not put AILZ80ASM in $TOOLPATH"
rm -f "$FILENAME"
Done "AILZ80ASM -> tools/AILZ80ASM"

# ---- S-OS boot disk (optional: sos / sosx1 / sosmz2500 --emit disk; needs mono) ----
# images/templates/SOSPROG.D88 is the pristine template slangbuild --emit disk copies from.
if [ "$HAVE_MONO" -eq 1 ]; then
  if curl -fsSL http://www.retropc.net/ohishi/s-os/SWXCV110.zip -o SWXCV110.zip \
     && unzip -qo SWXCV110.zip \
     && mv SWXCV110.d88 SOSPROG.D88 \
     && mono "${TOOLPATH}HuDisk.exe" SOSPROG.D88 -a ../env/S-OS/AUTOEXEC.BAT --ascii \
     && cp SOSPROG.D88 ../images/templates/; then
    Done "S-OS disk -> images/templates/SOSPROG.D88"
  else
    Skip "could not make the S-OS disk (images/templates/SOSPROG.D88). sos / sosx1 / sosmz2500 --emit disk need it. On Linux, mono may need libmono-i18n4.0-all. Run setupenv again later."
  fi
else
  Skip "mono not found: skipped the S-OS disk (images/templates/SOSPROG.D88) that sos / sosx1 / sosmz2500 --emit disk need. Install mono and run setupenv again if you need it."
fi

# LSX-Dodgers cannot be fetched and edited (its disk format is not readable by NDC), so it is not set up here.

# ---- pseudo DOS for MSX 0.16 (optional: images/dosformsx.dsk with AUTOEXEC.BAT) ----
if curl -fsSL https://github.com/tablacus/dosformsx/releases/download/0.16/dosformsx_016.zip -o dosformsx_016.zip \
   && unzip -qo dosformsx_016.zip \
   && "${TOOLPATH}ndc" P dosformsx.dsk 0 ../env/LSX-Dodgers/AUTOEXEC.BAT \
   && cp dosformsx.dsk ../images/; then
  Done "pseudo DOS for MSX disk -> images/dosformsx.dsk"
else
  Skip "could not make images/dosformsx.dsk (pseudo DOS for MSX 0.16). Run setupenv again later."
fi

cd .. && rm -rf temp

# ---- WLA-DX (only for the banjo (Furnace) sound driver samples) ----
# Used as a system binary on PATH; not installed here (setupenv does not install system packages).
if command -v wla-z80 > /dev/null 2>&1 && command -v wlalink > /dev/null 2>&1; then
  Done "WLA-DX (wla-z80 / wlalink) is on PATH"
else
  echo
  echo "Note: WLA-DX (wla-z80 / wlalink) is not on PATH."
  echo "  It is only needed for the banjo (Furnace) sound driver samples (examples/X1_BANJO*)."
  echo "    mac  : brew install wla-dx"
  echo "    linux: sudo apt install wla-dx   (or build https://github.com/vhelin/wla-dx)"
fi

echo
echo "setupenv finished."
echo "Done:$DONE"
if [ -n "$SKIPPED" ]; then
  echo "Skipped:$SKIPPED"
fi
echo
echo "Next: ./install.sh"
exit 0
