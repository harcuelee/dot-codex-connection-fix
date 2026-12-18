#!/bin/zsh -f
set -eu
cd -- "${0:A:h}"
out='Dot Codex.app'
if [[ -e "$out" || -L "$out" ]]; then
  print '当前目录已有 Dot Codex.app。请先移走旧版，再重新生成。'
  exit 1
fi
/usr/bin/osacompile -l JavaScript -o "$out" ./Dot-Codex.js
print '完成。请完全退出 ChatGPT，然后双击同目录下的 Dot Codex.app。'
