#!/bin/sh
# Checks a running BamCam-Server from outside: check.sh <address> <password>
set -eu
url=$1; password=$2
jar=$(mktemp); file=$(mktemp)
status() { curl -sS -o /dev/null -w '%{http_code}' "$@"; }
expect() { if [ "$2" != "$3" ]; then echo "$1: $2 instead of $3"; exit 1; fi; echo "$1: $2"; }

i=0
until curl -sS -o /dev/null "$url/login" 2>/dev/null; do
  i=$((i + 1)); if [ $i -gt 30 ]; then echo "no answer from $url"; exit 1; fi; sleep 1
done
expect "list without login" "$(status "$url/api/list?folder=")" 401
expect "wrong password" "$(status --data-urlencode "password=wrong-$password" "$url/login")" 403
expect "login" "$(status -c "$jar" --data-urlencode "password=$password" "$url/login")" 302
expect "page" "$(status -b "$jar" "$url/")" 200
expect "new folder" "$(status -b "$jar" -X POST "$url/api/folder?path=Check")" 201
echo "content $$" > "$file"
expect "write" "$(status -b "$jar" -H 'If-None-Match: *' -T "$file" "$url/api/file?path=Check/check.cb")" 204
curl -sS -b "$jar" "$url/api/file?path=Check/check.cb" | cmp - "$file"
echo "other content" > "$file"
expect "write over a file unseen" "$(status -b "$jar" -H 'If-None-Match: *' -T "$file" "$url/api/file?path=Check/check.cb")" 412
echo "The server works."
