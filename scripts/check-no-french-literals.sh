#!/usr/bin/env bash
# Fails if unlocalized French-accented characters are added to source.
# These files are intentionally excluded because they currently contain French UI/domain
# messages that are surfaced to the French-only owner; moving them to resx is tracked as
# localization cleanup rather than replacing them with English or accentless French.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
ALLOWLIST='BusinessManagementWindow.xaml.cs|BusinessServices.cs|FleetAssetService.cs|InvoiceFinancialService.cs|CalendarService.cs|TaskService.cs|IpcServer.cs|ReminderScheduler.cs|SettingsWindow.xaml.cs|MainWindow.xaml.cs'
if grep -rn '[éèêëàâäôöùûüçîïÉÈÊËÀÂÄÔÖÙÛÜÇÎÏ]' src --include='*.cs' \
   | grep -v '/obj/' | grep -v '/bin/' | grep -v '.Designer.cs' \
   | grep -vE "$ALLOWLIST"; then
    echo "ERROR: unlocalized French literals found outside the tracked localization allowlist" >&2
    exit 1
fi
echo "OK: no unlocalized French literals outside the tracked localization allowlist"
