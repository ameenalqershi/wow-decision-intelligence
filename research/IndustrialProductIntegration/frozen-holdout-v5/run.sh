#!/bin/bash
set -eu
p=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$p/../../.." && pwd)
split="$1"; out="$2"
case "$split" in calibration|evaluation) ;; *) exit 2;; esac
mkdir "$out"; out=$(cd "$out" && pwd)
verifier="$repo/research/IndustrialGeneralMath/bin/Release/net10.0/GeneralMath.dll"
proposal="$repo/research/IndustrialGeneralMath/proposal/bin/Release/net10.0/Proposal.dll"
(cd "$p" && sha256sum -c inputs.sha256) > "$out/input-check.txt"
(cd "$repo" && sha256sum -c "$p/build.sha256") > "$out/build-check.txt"
stage(){
 local name="$1"; shift; local rc=0
 /usr/bin/time -f 'wall=%e user=%U system=%S peakRssKiB=%M' -o "$name.resources" timeout 30s "$@" > "$name.stdout" 2> "$name.stderr" || rc=$?
 echo "$rc" > "$name.exit"
}
while IFS=$'\t' read -r id family file expected objective; do
 base="$out/$id"; s="$p/frozen/$file"
 stage "$base.identity" dotnet "$verifier" --identity "$s"
 source=""; semantic=""; read -r source semantic < "$base.identity.stdout" || true
 if [[ "$family" == signed-min || "$family" == signed-max ]]; then
  stage "$base.proposal" dotnet "$proposal" "$s"
  cp "$base.proposal.stdout" "$base.proof.json"
 else
  jq --arg id "$id" --arg source "$source" --arg semantic "$semantic" '.[]|select(.id==$id)|.witness+{source:$source,semantic:$semantic}' "$p/frozen/manifest.json" > "$base.proof.json"
  echo 0 > "$base.proposal.exit"
 fi
 stage "$base.verify" dotnet "$verifier" --verify "$s" "$source" "$semantic" "$base.proof.json"
 status=$(jq -r '.status//empty' "$base.verify.stdout" 2>/dev/null || true)
 value=$(jq -r '.objective//"-"' "$base.verify.stdout" 2>/dev/null || true)
 bound=$(jq -r '.bound//"-"' "$base.verify.stdout" 2>/dev/null || true)
 pass=false
 if [[ $(cat "$base.identity.exit") == 0 && $(cat "$base.proposal.exit") == 0 && $(cat "$base.verify.exit") == 0 && "$status" == "$expected" && "$value" == "$objective" && "$bound" == "$objective" && "$(sha256sum "$s"|cut -d' ' -f1)" == "${source,,}" ]]; then pass=true; fi
 jq -nc --arg id "$id" --arg family "$family" --arg expected "$expected" --arg status "$status" --arg obj "$value" --arg bound "$bound" --argjson pass "$pass" '{id:$id,family:$family,expected:$expected,status:$status,objective:$obj,bound:$bound,pass:$pass}' | tee -a "$out/results.jsonl"
done < <(jq -r --arg split "$split" '.[]|select(.split==$split)|[.id,.family,.file,.expected,(.objective//"-")]|@tsv' "$p/frozen/manifest.json")
jq -s '{total:length,passed:map(select(.pass))|length,failed:map(select(.pass|not))|length}' "$out/results.jsonl" | tee "$out/summary.json"
