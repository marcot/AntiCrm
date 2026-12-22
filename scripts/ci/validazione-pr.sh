#!/usr/bin/env bash
# Su main: il commit da rilasciare ha lo stesso albero di file di una validazione di PR già riuscita?
# Con il merge no-fast-forward il commit di merge ha lo stesso albero di refs/pull/N/merge validato nella PR,
# a meno che main non sia cambiato nel frattempo: in quel caso l'albero è diverso e la validazione completa riparte.
# Imposta l'output «giaValidato» (true/false). Qualunque errore porta a false: nel dubbio si valida tutto.
set -uo pipefail

esito() { echo "##vso[task.setvariable variable=giaValidato;isOutput=true]$1"; }
esito false

albero="$(git rev-parse 'HEAD^{tree}')" || exit 0
api="${SYSTEM_COLLECTIONURI%/}/${SYSTEM_TEAMPROJECT}/_apis"
auth=(--header "Authorization: Bearer ${SYSTEM_ACCESSTOKEN}")

build="$(curl --fail --silent --show-error "${auth[@]}" \
  "${api}/build/builds?definitions=${SYSTEM_DEFINITIONID}&reasonFilter=pullRequest&resultFilter=succeeded&statusFilter=completed&queryOrder=finishTimeDescending&\$top=20&api-version=7.1")" || exit 0

while read -r id commit; do
  [ -n "$commit" ] || continue
  alberoPr="$(curl --fail --silent "${auth[@]}" \
    "${api}/git/repositories/${BUILD_REPOSITORY_ID}/commits/${commit}?api-version=7.1" | jq -r '.treeId // empty')" || continue
  if [ "$alberoPr" = "$albero" ]; then
    echo "Albero ${albero} già validato dalla build di PR ${id} (commit ${commit}): build e test non si ripetono."
    esito true
    exit 0
  fi
done < <(jq -r '.value[] | "\(.id) \(.sourceVersion)"' <<<"$build")

echo "Nessuna validazione di PR riuscita per l'albero ${albero}: si valida tutto."
