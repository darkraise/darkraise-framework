# One OpenSSH release built from its portable tarball with the release's defaults, and with PAM: without it sshd names
# keyboard-interactive and refuses it without asking a question. The service has no file of its own in /etc/pam.d, so
# PAM takes the base image's "other", which checks the account's password. Beside it stand the programs that tests run on the
# server: sk-dummy.so, OpenSSH's own security key in software, in a folder that ssh-agent allows by itself, and puttygen.
FROM debian:bookworm-slim@sha256:e67eeead736ff7bbe258ef088bff683635c561b1fcfefad0806c1df4ab49ce0e AS build
ARG VERSION
ARG SHA256
RUN apt-get update \
 && apt-get install -y --no-install-recommends build-essential ca-certificates curl libpam0g-dev libssl-dev zlib1g-dev \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /src
RUN curl -fsSL --retry 3 -o openssh.tar.gz "https://cdn.openbsd.org/pub/OpenBSD/OpenSSH/portable/openssh-${VERSION}.tar.gz" \
 && echo "${SHA256}  openssh.tar.gz" | sha256sum -c - \
 && tar -xzf openssh.tar.gz --strip-components=1 \
 && ./configure --prefix=/opt/openssh --sysconfdir=/opt/openssh/etc --with-privsep-path=/var/empty --with-privsep-user=sshd --with-pam \
 && make -j"$(nproc)" \
 && make regress/misc/sk-dummy/sk-dummy.so \
 && make install-nokeys

FROM debian:bookworm-slim@sha256:e67eeead736ff7bbe258ef088bff683635c561b1fcfefad0806c1df4ab49ce0e
RUN apt-get update \
 && apt-get install -y --no-install-recommends libpam0g libssl3 putty-tools zlib1g \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /var/empty \
 && chmod 0755 /var/empty \
 && useradd --system --no-create-home --home-dir /var/empty --shell /usr/sbin/nologin sshd \
 && useradd --create-home --shell /bin/bash darkraise \
 && install -d -m 0700 -o darkraise -g darkraise /home/darkraise/.ssh
COPY --from=build /opt/openssh /opt/openssh
COPY --from=build /src/regress/misc/sk-dummy/sk-dummy.so /usr/local/lib/sk-dummy.so
COPY entrypoint.sh /usr/local/bin/darkraise-entrypoint
RUN chmod 0755 /usr/local/bin/darkraise-entrypoint
ENTRYPOINT ["/usr/local/bin/darkraise-entrypoint"]
