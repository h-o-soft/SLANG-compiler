#!/usr/bin/env bash
# slash用：ローカル開発用のコンパイラ一式を構築する。S-OS・IOCSなどの他環境も含む。
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
workspace=$(dirname -- "$repo")

# slash用：.NET SDKとキャッシュの場所を設定し、一時出力を指定領域へ集める。
export DOTNET_ROOT="${SLANG_DOTNET_ROOT:-$workspace/.tools/dotnet}"
if [[ ! -x "$DOTNET_ROOT/dotnet" ]]; then
  echo 'A .NET 10 SDK is required; set DOTNET_ROOT to its installation.' >&2
  exit 1
fi
export PATH="$DOTNET_ROOT:$PATH"
cache="${SLANG_BUILD_CACHE:-/mnt/d/home/SLANG-build-cache}"
export DOTNET_CLI_HOME="$cache/dotnet-home"
export NUGET_PACKAGES="$cache/nuget"
export TMPDIR="$cache/tmp"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$cache/dotnet-bundles"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES" "$TMPDIR" "$DOTNET_BUNDLE_EXTRACT_BASE_DIR" "$repo/build"

# slash用：既存installへ直接書き込まず、別ディレクトリで全ツールを完成させる。
stage="$repo/build/local-install-$$"
mkdir "$stage"
for project in CLI Build SlfsPack HuBasic; do
  dotnet publish "$repo/src/SLANGCompiler.$project" -c Release --self-contained false \
    -p:UseSharedCompilation=false -o "$stage/bin"
done
cp -a "$repo/include" "$stage/include"
cp -a "$repo/runtime" "$stage/runtime"
cp -a "$repo/examples" "$stage/examples"
for name in LICENSE LICENSE-APACHE-2.0.txt THIRD_PARTY_NOTICES.md; do
  if [[ -f "$repo/$name" ]]; then cp "$repo/$name" "$stage/$name"; fi
done
if [[ ! -x "$repo/tools/AILZ80ASM" ]]; then
  echo 'Install AILZ80ASM in tools/AILZ80ASM first.' >&2
  exit 1
fi
cp "$repo/tools/AILZ80ASM" "$stage/bin/AILZ80ASM"
chmod +x "$stage/bin/AILZ80ASM"

# slash用：以前のinstallを退避してから完成した構築物へ切り替える。
if [[ -e "$repo/install" ]]; then
  mv "$repo/install" "$repo/build/install-before-$(date +%Y%m%d-%H%M%S)-$$"
fi
mv "$stage" "$repo/install"
"$repo/install/bin/slangc" --version
"$repo/install/bin/slangbuild" --version
printf 'Installed: %s\n' "$repo/install"
