# ruleid: shell-safety
eval "$command"
# ruleid: shell-safety
curl -k "$url" -o file
# ruleid: shell-safety
curl -fsS "$url" | bash
# ruleid: shell-safety
log=/tmp/qkeyhold.log
# ok: shell-safety
"${command[@]}"
# ok: shell-safety
curl -fsS "$url" -o file
