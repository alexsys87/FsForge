#!/bin/bash
# The overlay of an OpenWrt system behind its SquashFS, checked against the kernel's overlayfs.
# Sourced by tests/verify-linux.sh (needs its $F, scan.py, ok and bad; root for loop and overlay mounts).
#
# The kernel itself makes the overlay: a SquashFS from mksquashfs is mounted as the lower layer, an ext4 from
# mke2fs (with upper and work, as libfstools lays it out) as the upper one, and files are changed, deleted,
# replaced and renamed through overlayfs - once with the defaults of OpenWrt, once with redirect_dir=on and
# metacopy=on. The partition (SquashFS, ext4 at the next 64 KiB boundary) must then list in FsForge as the
# kernel listed the merged mount. FsForge edits it; the SquashFS must stay byte for byte, e2fsck must find the
# overlay clean, and the kernel must show the edited overlay as FsForge does. Finally the overlay merged into
# the SquashFS (mergeoverlay=1) must be what the kernel showed, without an overlay behind it.
#
# The hard link column is left out of the comparison: overlayfs reports the link count of the lower inode,
# also when a whiteout hides one of its names.

ov_case() { # name "mount options"
  local n=$1 opts=$2 d=ov/$1
  rm -rf $d; mkdir -p $d/tree $d/l $d/o $d/m
  local T=$d/tree
  mkdir -p $T/etc/config $T/bin $T/sbin $T/usr/lib/opkg $T/www/luci-static/res $T/root $T/lib/modules/6.6
  echo "config interface 'lan'" > $T/etc/config/network; echo "config system" > $T/etc/config/system; echo dropbear > $T/etc/config/dropbear
  cp /bin/ls $T/bin/busybox; ln $T/bin/busybox $T/bin/ash; ln -s busybox $T/bin/sh; ln -s ../bin/busybox $T/sbin/init
  for i in 1 2 3; do head -c $((i*7000)) /dev/urandom > $T/usr/lib/lib$i.so; done
  echo '<html>' > $T/www/index.html; echo css > $T/www/luci-static/res/a.css; echo ko > $T/lib/modules/6.6/x.ko
  setfattr -n user.tag -v lower $T/etc/config/network
  mksquashfs $T $d/sq -comp xz -all-root -quiet -noappend >/dev/null
  local at; at=$(python3 -c "import os; n=os.path.getsize('$d/sq'); a=(n+0xffff)//0x10000*0x10000; open('$d/sq','ab').write(b'\0'*(a-n)); print(a)")
  truncate -s 16M $d/ov; mkfs.ext4 -q -F -L rootfs_data $d/ov
  mount -o loop,ro $d/sq $d/l && mount -o loop $d/ov $d/o || { bad "overlay $n: loop mounts failed"; return; }
  mkdir $d/o/upper $d/o/work; ln -s 2 $d/o/.fs_state
  if ! mount -t overlay overlay -o lowerdir=$d/l,upperdir=$d/o/upper,workdir=$d/o/work$opts $d/m 2> out/ov.$n.err; then
    umount $d/o $d/l; bad "overlay $n: overlayfs mount failed: $(cat out/ov.$n.err)"; return
  fi
  # What a device does to its root filesystem.
  echo "config interface 'wan'" > $d/m/etc/config/network
  echo new > $d/m/etc/config/wireless; chmod 600 $d/m/etc/config/wireless
  rm $d/m/etc/config/dropbear $d/m/bin/ash $d/m/usr/lib/lib1.so
  rm -rf $d/m/www/luci-static; mkdir $d/m/www/luci-static; echo mine > $d/m/www/luci-static/only.css
  mv $d/m/lib/modules/6.6 $d/m/lib/modules/6.7
  chmod 700 $d/m/root; chown 1:1 $d/m/usr/lib/lib2.so; chmod 711 $d/m/usr/lib/lib2.so
  setfattr -n user.extra -v yes $d/m/usr/lib/lib3.so
  ln -s /tmp/x $d/m/etc/link; mkfifo $d/m/etc/fifo; mknod $d/m/etc/null c 1 3
  echo pkg > $d/m/usr/lib/opkg/status; ln $d/m/usr/lib/opkg/status $d/m/usr/lib/opkg/status.hl; mv $d/m/usr/lib/opkg $d/m/opkg
  python3 scan.py $d/m | cut -f1-7,9 > $d/kernel1.txt
  umount $d/m $d/o $d/l
  cat $d/sq $d/ov > $d/part.bin

  if $F dump $d/part.bin 2> out/ov.$n.err | cut -f1-7,9 > $d/fsforge1.txt && cmp -s $d/kernel1.txt $d/fsforge1.txt; then
    ok "overlay $n: FsForge shows the partition as the kernel's overlayfs"
  else bad "overlay $n: merged view differs: $(head -c 200 out/ov.$n.err)"; diff $d/kernel1.txt $d/fsforge1.txt | head -4 | cut -c1-200; fi

  echo added > $d/added.txt
  if $F edit $d/part.bin $d/part.bin rm:/etc/config/system rm:/usr/lib/lib3.so mkdir:/opt add:/opt:$d/added.txt chmod:640:/etc/config/network \
       rm:/etc/config/wireless rm:/www verify=content 2> out/ov.$n.edit.err >/dev/null; then
    dd if=$d/part.bin of=$d/sq2 bs=$at count=1 status=none; dd if=$d/part.bin of=$d/ov2 bs=$at skip=1 status=none
    cmp -s $d/sq2 $d/sq && ok "overlay $n: the SquashFS stays byte for byte" || bad "overlay $n: the SquashFS changed"
    e2fsck -fn $d/ov2 > out/ov.$n.fsck 2>&1 && ok "overlay $n: e2fsck finds the written overlay clean" || { bad "overlay $n: e2fsck"; tail -3 out/ov.$n.fsck; }
    mount -o loop,ro $d/sq2 $d/l && mount -o loop $d/ov2 $d/o && mount -t overlay overlay -o lowerdir=$d/l,upperdir=$d/o/upper,workdir=$d/o/work$opts $d/m
    python3 scan.py $d/m | cut -f1-7,9 > $d/kernel2.txt
    umount $d/m $d/o $d/l
    $F dump $d/part.bin 2>/dev/null | cut -f1-7,9 > $d/fsforge2.txt
    cmp -s $d/kernel2.txt $d/fsforge2.txt && ! grep -q "^/www" $d/kernel2.txt && grep -q "^/opt/added.txt" $d/kernel2.txt \
      && ok "overlay $n: the kernel shows the overlay FsForge wrote as FsForge does" \
      || { bad "overlay $n: after the edit"; diff $d/kernel2.txt $d/fsforge2.txt | head -4 | cut -c1-200; }

    if $F convert $d/part.bin $d/merged.bin mergeoverlay=1 verify=content 2> out/ov.$n.merge.err >/dev/null \
       && ! $F info $d/merged.bin 2>/dev/null | grep -q "^Overlay:" && mount -o loop,ro $d/merged.bin $d/l; then
      python3 scan.py $d/l | cut -f1-7,9 > $d/kernel3.txt; umount $d/l
      # The root folder of a SquashFS has no extended attributes of its own to compare with the upper folder's.
      cmp -s <(tail -n +2 $d/kernel2.txt) <(tail -n +2 $d/kernel3.txt) && ok "overlay $n: merged into a SquashFS the kernel mounts with the same content" \
        || { bad "overlay $n: merged SquashFS differs"; diff $d/kernel2.txt $d/kernel3.txt | head -4 | cut -c1-200; }
    else bad "overlay $n: mergeoverlay=1: $(cat out/ov.$n.merge.err)"; fi
  else bad "overlay $n: edit: $(cat out/ov.$n.edit.err)"; fi
}

ov_run() {
  echo "SquashFS + overlay (OpenWrt rootfs_data)"
  command -v setfattr >/dev/null && command -v mksquashfs >/dev/null || { echo "  skip  (needs attr and squashfs-tools)"; return; }
  grep -qw overlay /proc/filesystems || modprobe overlay 2>/dev/null
  grep -qw overlay /proc/filesystems || { echo "  skip  (the kernel has no overlayfs)"; return; }
  mkdir -p ov
  ov_case openwrt ""
  ov_case redirect ",redirect_dir=on,metacopy=on"
}
