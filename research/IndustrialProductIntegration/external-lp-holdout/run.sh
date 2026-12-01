#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
split="$1"; inp=$(realpath "$2"); out="$3"; mkdir "$out"; out=$(realpath "$out")
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
verifier="$repo/research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll"
proposal="$repo/research/IndustrialGeneralMath/proposal/bin/Release/net10.0/Proposal.dll"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
(cd "$repo" && sha256sum -c "$p/assembly.sha256") > "$out/build-check.txt"
stage(){
 local name="$1"; shift; local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
while IFS=$'\t' read -r s id hash ref; do
 [[ "$s" == "$split" ]] || continue
 input="$inp/$id.mps.gz"; base="$out/$id"
 [[ "$(sha256sum "$input"|cut -d' ' -f1)" == "$hash" ]]
 stage "$base.identity" dotnet "$verifier" --identity "$input"
 source=""; semantic=""; read -r source semantic < "$base.identity.stdout" || true
 stage "$base.proposal" dotnet "$proposal" "$input" --basis
 stage "$base.verify" dotnet "$verifier" --verify "$input" "$source" "$semantic" "$base.proposal.stdout"
 stage "$base.reference" dotnet run "$p/Check.cs" -- "$base.verify.stdout" "$ref"
 status=$(jq -r '.status//empty' "$base.verify.stdout" 2>/dev/null || true)
 objective=$(jq -r '.objective//empty' "$base.verify.stdout" 2>/dev/null || true)
 bound=$(jq -r '.bound//empty' "$base.verify.stdout" 2>/dev/null || true)
 pass=false
 if [[ $(cat "$base.identity.exit") == 0 && $(cat "$base.proposal.exit") == 0 && $(cat "$base.verify.exit") == 0 && $(cat "$base.reference.exit") == 0 && "${source,,}" == "$hash" ]]; then pass=true; fi
 jq -nc --arg id "$id" --arg ref "$ref" --arg status "$status" --arg obj "$objective" --arg bound "$bound" --argjson pass "$pass" '{id:$id,reference:$ref,status:$status,objective:$obj,bound:$bound,pass:$pass}' | tee -a "$out/results.jsonl"
done < "$p/manifest.tsv"
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
