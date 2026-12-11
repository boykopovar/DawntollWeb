#!/bin/sh
set -eu
cd /state
umask 077
if [ ! -s secret ]; then
    od -An -N32 -tx1 /dev/urandom | tr -d ' \n' > secret.tmp
    [ "$(wc -c < secret.tmp)" -eq 64 ]
    mv secret.tmp secret
fi
printf 'static-auth-secret=%s\n' "$(cat secret)" > turn.conf.tmp
mv turn.conf.tmp turn.conf
# Both application containers mount this private volume read-only.
chmod 444 secret turn.conf
