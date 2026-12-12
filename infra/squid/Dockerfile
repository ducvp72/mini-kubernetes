FROM alpine:3.21

RUN apk add --no-cache squid busybox-extras \
    && mkdir -p /var/log/squid /var/run/squid /var/cache/squid \
    && chown -R squid:squid /var/log/squid /var/run/squid /var/cache/squid /etc/squid

COPY squid.local.conf /etc/squid/squid.local.conf
COPY squid.k8s.conf /etc/squid/squid.k8s.conf
COPY squid.local.conf /etc/squid/squid.conf

RUN chown -R squid:squid /etc/squid

EXPOSE 3128

HEALTHCHECK --interval=10s --timeout=3s --start-period=5s --retries=3 \
    CMD nc -z 127.0.0.1 3128 || exit 1

USER squid

CMD ["squid", "-N", "-f", "/etc/squid/squid.conf"]
