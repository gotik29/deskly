#!/bin/zsh
# Сборка и установка Deskly в ~/Applications.
# Нужны Xcode (из App Store), xcodegen (brew install xcodegen) и вход в Apple ID
# в Xcode → Settings → Accounts (бесплатного аккаунта достаточно).
#   ./scripts/build.sh            — собрать и установить
#   ./scripts/build.sh --relaunch — то же и сразу запустить (так обновляется приложение само)
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"

if ! xcodebuild -version >/dev/null 2>&1; then
  echo "Нужен полный Xcode из App Store. После установки выполните:"
  echo "  sudo xcode-select -s /Applications/Xcode.app && sudo xcodebuild -runFirstLaunch"
  exit 1
fi
command -v xcodegen >/dev/null || { echo "Нужен xcodegen: brew install xcodegen"; exit 1; }

# Команда разработчика: берём из сертификата Apple Development (поле OU)
if [[ ! -f Signing.xcconfig && ! -f Personal/Personal.xcconfig ]]; then
  TEAM=$(security find-certificate -a -c "Apple Development" -p 2>/dev/null \
    | openssl x509 -noout -subject 2>/dev/null | sed -n 's/.*OU *= *\([A-Z0-9]\{10\}\).*/\1/p' | head -1 || true)
  if [[ -z "${TEAM:-}" ]]; then
    echo "Не нашёл сертификат Apple Development."
    echo "Откройте Xcode → Settings → Accounts, войдите в Apple ID, выберите команду → Manage Certificates → + → Apple Development."
    exit 1
  fi
  cat > Signing.xcconfig <<EOF
DEVELOPMENT_TEAM = $TEAM
BUNDLE_PREFIX = dev.t$(echo $TEAM | tr 'A-Z' 'a-z')
EOF
  echo "Команда разработчика: $TEAM"
fi

xcodegen generate --quiet

# имена берём из настроек сборки (у личной сборки автора они другие)
SETTINGS=$(xcodebuild -project Deskly.xcodeproj -target Deskly -configuration Release -showBuildSettings 2>/dev/null)
get() { echo "$SETTINGS" | sed -n "s/^ *$1 = //p" | head -1 }
PRODUCT="$(get FULL_PRODUCT_NAME)"
EXE="$(get EXECUTABLE_NAME)"
TEAM="$(get DEVELOPMENT_TEAM)"
GROUP="$TEAM.$(get APP_GROUP_NAME)"

xcodebuild -project Deskly.xcodeproj -scheme Deskly -configuration Release \
  -derivedDataPath build.noindex -allowProvisioningUpdates -quiet build

APP="build.noindex/Build/Products/Release/$PRODUCT"
DEST="$HOME/Applications/$PRODUCT"
mkdir -p "$HOME/Applications"
LSREG=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister
pkill -x "$EXE" 2>/dev/null || true
pkill -f "$DEST/Contents/PlugIns/" 2>/dev/null || true
# снимаем старую регистрацию: иначе система путает версии и перестаёт перерисовывать виджет
# («Bundle version did not match; LaunchServices DB may need to be rebuilt»)
pluginkit -r "$DEST/Contents/PlugIns/"*.appex 2>/dev/null || true
[[ -d "$DEST" ]] && "$LSREG" -u "$DEST" 2>/dev/null || true
rm -rf "$DEST"
ditto "$APP" "$DEST"
"$LSREG" -u "$PWD/$APP" 2>/dev/null || true
"$LSREG" -f -R -trusted "$DEST" || true
pluginkit -a "$DEST/Contents/PlugIns/"*.appex 2>/dev/null || true

# приложение запоминает, где лежит его код — для кнопки «Обновить»
defaults write "$HOME/Library/Group Containers/$GROUP/Library/Preferences/$GROUP.plist" sourcePath "$ROOT"

if [[ "${1:-}" == "--relaunch" ]]; then
  open -g -a "$DEST" --args --background
fi
echo "Готово: $DEST"
