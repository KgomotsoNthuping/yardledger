#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
url='https://github.com/liberationfonts/liberation-fonts/files/7261482/liberation-fonts-ttf-2.1.5.tar.gz'
curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' "$url" -o "$work/fonts.tar.gz"
printf '%s  %s\n' '7191c669bf38899f73a2094ed00f7b800553364f90e2637010a69c0e268f25d0' "$work/fonts.tar.gz" | sha256sum --check --status
tar -xzf "$work/fonts.tar.gz" -C "$work"
source="$work/liberation-fonts-ttf-2.1.5"
target="$root/src/YardLedger.Api/StatementFonts"
mkdir -p "$target"
for name in LiberationSans-Regular.ttf LiberationSans-Bold.ttf LICENSE; do
    install -m 0644 "$source/$name" "$target/$name"
done
