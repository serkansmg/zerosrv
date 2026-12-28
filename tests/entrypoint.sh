#!/bin/sh
# deploy/controller/controller testi. Tek kullanımlık controller container'ında çalışır:
# docker compose build controller
# docker run --rm --user 1654 --tmpfs /data:uid=1654 -v "$PWD/tests/entrypoint.sh:/test.sh:ro" zerosrv-controller sh /test.sh
set -u
home=/data/controller; inbox=/data/restore; mkdir -p $home $inbox; bin=/tmp/bin; mkdir -p $bin; export PATH="$bin:$PATH"
printf '#!/bin/sh\n[ -e %s/identity.secret ] || echo URETILDI > %s/identity.secret\ntrap "exit 0" TERM\nwhile :; do sleep 0.1; done\n' $home $home > $bin/zerotier-one; chmod +x $bin/zerotier-one
bad=0
check() { if [ "$2" = "$3" ]; then echo "OK   $1"; else echo "HATA $1: '$2' yerine '$3'"; bad=1; fi; }
reset() { rm -rf $home/* $inbox/*; mkdir -p $home/controller.d; echo eski > $home/identity.secret; echo eski > $home/identity.public; echo eski > $home/controller.d/n; }
offer() { mkdir -p $inbox/s/controller.d; for f in identity.secret identity.public controller.d/n; do echo yeni > $inbox/s/$f; done; mv $inbox/s $inbox/ready; }
run() { controller > /tmp/log 2>&1 & p=$!; sleep "$1"; kill -TERM $p 2>/dev/null; wait $p; }
secret() { cat $home/identity.secret; }
kept() { cat $home/before-restore/*/data/identity.secret 2>/dev/null | tr '\n' ' '; }

reset; offer; run 1
check "açılışta geri yükler" yeni "$(secret)"; check "eski kimlik saklanır" "eski " "$(kept)"

reset; controller > /tmp/log 2>&1 & p=$!; sleep 0.5; offer; sleep 2.5; kill -TERM $p; wait $p
check "çalışırken geri yükler" yeni "$(secret)"; check "gelen kutusu boşalır" "" "$(ls $inbox)"

reset; offer; printf '#!/bin/sh\nexit 1\n' > $bin/cp; chmod +x $bin/cp; run 0.5; rm $bin/cp; run 0.5
check "disk doluyken eski kimlik yerinde kalır" eski "$(secret)"; check "ağlar yerinde kalır" eski "$(cat $home/controller.d/n)"

# Değişim her olası noktada kesilsin; sonraki açılış tamamlamalı.
real=$(command -v mv)
for n in 1 2 3 4 5 6 7 8 9; do
    reset; offer; echo 0 > /tmp/n
    printf '#!/bin/sh\nn=$(($(cat /tmp/n)+1)); echo $n > /tmp/n; [ $n -ne %s ] || { kill -9 $PPID; exit 1; }\nexec %s "$@"\n' $n "$real" > $bin/mv; chmod +x $bin/mv
    run 0.5; rm $bin/mv; run 0.5
    check "$n. adımda kesilince tamamlanır" "yeni yeni eski " "$(secret) $(cat $home/controller.d/n) $(kept)"
done
exit $bad
