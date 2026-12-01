#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
split="$1"; out="$2"
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
mkdir "$out"; out=$(cd "$out" && pwd)
cli="$repo/apps/Cli/bin/Release/net10.0/wowdi.dll"
sha256sum -c "$p/assembly.sha256" > "$out/build-check.txt"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
date -u +%FT%TZ > "$out/started.txt"
stage(){
 local name="$1"; shift
 local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
while IFS=$'\t' read -r id file goal hash; do
 s="$p/frozen/$file"; base="$out/$id"; proof="$base.proof.json"
 stage "$base.oracle" dotnet run "$p/Oracle.cs" -- "$s" "$goal"
 stage "$base.solve" dotnet "$cli" study solve "$s" --goal "$goal" --seconds 10 --evidence "$proof" --format json
 if [[ -f "$proof" ]]; then
  stage "$base.verify" dotnet "$cli" study verify "$s" --evidence "$proof" --format json
 else
  echo 125 > "$base.verify.exit"; touch "$base.verify.stdout" "$base.verify.stderr"
 fi
 read -r expected value < "$base.oracle.stdout" || true
 actual=$(jq -r '.payload.fields.status // empty' "$base.verify.stdout" 2>/dev/null || true)
 objective=$(jq -r '.payload.fields.details|fromjson|.objective // empty' "$base.verify.stdout" 2>/dev/null || true)
 bound=$(jq -r '.payload.fields.details|fromjson|.lowerBound // empty' "$base.verify.stdout" 2>/dev/null || true)
 bytes=0; proofhash=""; sourcehash=""
 if [[ -f "$proof" ]]; then
  bytes=$(wc -c < "$proof"); proofhash=$(sha256sum "$proof" | cut -d' ' -f1)
  sourcehash=$(jq -r '.sourceSha256 // empty' "$proof" 2>/dev/null || true)
 fi
 pass=false
 if [[ $(cat "$base.oracle.exit") == 0 && $(cat "$base.solve.exit") == 0 && $(cat "$base.verify.exit") == 0 && "$hash" == "$sourcehash" && "$expected" == "$actual" && "${value:-}" == "$objective" && "${value:-}" == "$bound" && ( "$expected" == ProvenOptimal || "$expected" == ProvenInfeasible ) ]]; then pass=true; fi
 jq -nc --arg id "$id" --arg split "$split" --arg hash "$hash" --arg expected "$expected" --arg expectedValue "${value:-}" --arg status "$actual" --arg objective "$objective" --arg bound "$bound" --arg proofhash "$proofhash" --argjson bytes "$bytes" --argjson pass "$pass" --argjson oracleExit "$(cat "$base.oracle.exit")" --argjson solveExit "$(cat "$base.solve.exit")" --argjson verifyExit "$(cat "$base.verify.exit")" '{id:$id,split:$split,sourceSha256:$hash,expectedStatus:$expected,expectedObjective:$expectedValue,status:$status,objective:$objective,bound:$bound,proofSha256:$proofhash,proofBytes:$bytes,oracleExit:$oracleExit,solveExit:$solveExit,verifyExit:$verifyExit,pass:$pass}' | tee -a "$out/results.jsonl"
done < <(jq -r --arg split "$split" '.[]|select(.split==$split)|[.id,.file,.goal,.sha256]|@tsv' "$p/frozen/cases.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length,timeouts:map(select(.oracleExit==124 or .solveExit==124 or .verifyExit==124))|length}' "$out/results.jsonl" | tee "$out/summary.json"
