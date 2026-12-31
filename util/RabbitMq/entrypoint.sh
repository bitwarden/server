#!/bin/sh

# Run the broker as the host's LOCAL_UID/LOCAL_GID (from uid.env), like the other Bitwarden
# images, so the bind-mounted data directory is owned by that user on the host.

LUID=${LOCAL_UID:-0}
LGID=${LOCAL_GID:-0}

# Step down from host root to well-known nobody/nogroup user

if [ $LUID -eq 0 ]
then
    LUID=65534
fi
if [ $LGID -eq 0 ]
then
    LGID=65534
fi

if [ "$(id -u)" = "0" ]
then
    groupmod -o -g $LGID rabbitmq >/dev/null 2>&1
    usermod -o -u $LUID -g rabbitmq rabbitmq >/dev/null 2>&1
fi

# The upstream entrypoint chowns /var/lib/rabbitmq to the rabbitmq user and steps down to it.
exec docker-entrypoint.sh "$@"
