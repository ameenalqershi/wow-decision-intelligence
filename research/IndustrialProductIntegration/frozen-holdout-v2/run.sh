#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
split="$1"; out="$2"
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
sha256sum -c "$p/../frozen-holdout/assembly.sha256" > "$out/build-check.txt"
date -u +%FT%TZ > "$out/started.txt"
stage(){
 local name="$1"; shift; local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
check(){
 local base="$1" s="$2" expected="$3" val="$4" ok=false
 local status objective bound digest actualhash
 status=$(jq -r '.payload.fields.status // empty' "$base.verify.stdout" 2>/dev/null || true)
 objective=$(jq -r '.payload.fields.details|fromjson|.objective // empty|if type=="array" then tojson else . end' "$base.verify.stdout" 2>/dev/null || true)
 bound=$(jq -r '.payload.fields.details|fromjson|(.lowerBound // .bound // empty)|if type=="array" then tojson else . end' "$base.verify.stdout" 2>/dev/null || true)
 digest=$(sha256sum "$s"|cut -d' ' -f1)
 actualhash=$(jq -r '.sourceSha256 // empty' "$base.proof.json" 2>/dev/null || true)
 if [[ $(cat "$base.solve.exit") == 0 && $(cat "$base.verify.exit") == 0 && "$digest" == "$actualhash" && "$status" == "$expected" && "$objective" == "$val" && "$bound" == "$val" && -n "$expected" ]]; then ok=true; fi
 jq -nc --arg case "$(basename "$base")" --arg status "$status" --arg objective "$objective" --arg bound "$bound" --arg expected "$expected" --arg val "$val" --argjson pass "$ok" '{case:$case,status:$status,objective:$objective,bound:$bound,expectedStatus:$expected,expectedObjective:$val,pass:$pass}' > "$base.check.json"
}
while IFS=$'\t' read -r id family file revised; do
 base="$out/$id"; s="$p/frozen/$file"
 cmd=solve; verify=verify; opts=(--seconds 10)
 if [[ "$family" == schedule || "$family" == policy ]]; then cmd="$family-solve"; verify="$family-verify"; opts=(); fi
 if [[ "$family" == memory ]]; then
  stage "$base.capture" dotnet "$cli" study linked-cache-save "$s" --suffix-groups 10 --seconds 10 --checkpoint "$base.checkpoint.json" --format json
  s="$p/frozen/$revised"
 fi
 stage "$base.oracle" dotnet run "$p/Oracle.cs" -- "$s" "$family"
 expected=""; val=""; read -r expected val < "$base.oracle.stdout" || true
 stage "$base.solve" dotnet "$cli" study "$cmd" "$s" "${opts[@]}" --evidence "$base.proof.json" --format json
 stage "$base.verify" dotnet "$cli" study "$verify" "$s" --evidence "$base.proof.json" --format json
 check "$base" "$s" "$expected" "$val"
 pass=$(jq -r .pass "$base.check.json")
 if [[ $(cat "$base.oracle.exit") != 0 ]]; then pass=false; fi
 if [[ "$family" == memory ]]; then
  stage "$base.cached.solve" dotnet "$cli" study linked-cache-solve "$s" --checkpoint "$base.checkpoint.json" --seconds 10 --evidence "$base.cached.proof.json" --format json
  stage "$base.cached.verify" dotnet "$cli" study verify "$s" --evidence "$base.cached.proof.json" --format json
  check "$base.cached" "$s" "$expected" "$val"
  reuse=$(jq -r '.payload.fields.details|fromjson|.resolve.reusedGroups // 0' "$base.cached.solve.stdout" 2>/dev/null || echo 0)
  if [[ $(cat "$base.capture.exit") != 0 || $(jq -r .pass "$base.cached.check.json") != true || "$reuse" != 10 ]]; then pass=false; fi
 fi
 jq -c --arg family "$family" --argjson pass "$pass" '.+{family:$family,pass:$pass}' "$base.check.json" | tee -a "$out/results.jsonl"
done < <(jq -r --arg s "$split" '.[]|select(.split==$s)|[.id,.family,.file,(.revised//"-")]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
