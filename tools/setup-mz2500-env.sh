# slash用：sourceで読み込み、MZ-2500向けのコンパイラ環境を現在のシェルへ設定する。
# S-OS・IOCS・slash共通。通常実行では呼出し元の環境変数は変更できない。

_slang_repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
export DOTNET_ROOT="${SLANG_DOTNET_ROOT:-$(dirname -- "$_slang_repo")/.tools/dotnet}"
export SLANG_HOME="$_slang_repo/install"
export SLANG_BUILD_CACHE="${SLANG_BUILD_CACHE:-/mnt/d/home/SLANG-build-cache}"
export PATH="$SLANG_HOME/bin:$DOTNET_ROOT:$PATH"

# slash用：ビルドの一時ファイルとキャッシュは指定した作業領域にまとめる。
export DOTNET_CLI_HOME="$SLANG_BUILD_CACHE/dotnet-home"
export NUGET_PACKAGES="$SLANG_BUILD_CACHE/nuget"
export TMPDIR="$SLANG_BUILD_CACHE/tmp"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$SLANG_BUILD_CACHE/dotnet-bundles"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES" "$TMPDIR" "$DOTNET_BUNDLE_EXTRACT_BASE_DIR"
unset _slang_repo
