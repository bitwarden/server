FROM rabbitmq:4.4.2-alpine

LABEL com.bitwarden.product="bitwarden"

# shadow provides usermod/groupmod, used to run the broker as the host's LOCAL_UID/LOCAL_GID.
RUN apk add --no-cache shadow

COPY util/RabbitMq/entrypoint.sh /bitwarden-entrypoint.sh
RUN chmod +x /bitwarden-entrypoint.sh

HEALTHCHECK --start-period=60s --interval=10s --timeout=10s --retries=6 \
    CMD rabbitmq-diagnostics -q check_port_connectivity || exit 1

ENTRYPOINT ["/bitwarden-entrypoint.sh"]
CMD ["rabbitmq-server"]
