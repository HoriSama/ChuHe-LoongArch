#!/bin/sh
export PATH=/bin:/sbin:/usr/bin:/usr/sbin
mount -t proc proc /proc
mount -t sysfs sys /sys
mount -t devtmpfs dev /dev
sh /load
uname -a
ip link set lo up
ip link set eth0 up
ip addr add 10.0.2.15/24 dev eth0
ip route add default via 10.0.2.2
echo nameserver 10.0.2.3 >/etc/resolv.conf
mkdir -p /data
mount /dev/vda /data || poweroff -f
if [ ! -f /data/.ready ]; then
 cp -a /bin /etc /lib /sbin /usr /var /root /home /tmp /run /data/ && touch /data/.ready || poweroff -f
else
 echo PERSIST_OK
fi
for d in proc sys dev; do mkdir -p /data/$d; mount -o bind /$d /data/$d; done
mkdir -p /data/opt/chuhe
mount -o bind /source /data/opt/chuhe
touch /data/car
mount -o bind /car /data/car
cd /data
case "$(cat /proc/cmdline)" in
 *setupdev*)
 echo http://10.0.2.2:18621/main > /data/tmp/repo
 chroot . apk --repositories-file /tmp/repo --no-progress add g++ musl-dev gdb cmake make git python3 linux-headers
 chroot . sh -c 'for t in gcc g++ gdb cmake git python3; do $t --version | head -1; done'
 ;;
 *builddev*)
 chroot . sh -ec 'cd /opt/chuhe; cmake -S . -B /root/build; cmake --build /root/build -j2; ctest --test-dir /root/build --output-on-failure; gdb -batch -ex "file /root/build/car" -ex "show architecture"; /car' ;;
 *consoledev*) chroot . /bin/sh -i ;;
 *drivecar*) chroot . /car drive ;;
 *) chroot . /car ;;
esac
echo CAR_EXIT=$?
cd /
sync
for d in proc sys dev; do umount /data/$d; done
umount /data/car /data/opt/chuhe
umount /data
poweroff -f

