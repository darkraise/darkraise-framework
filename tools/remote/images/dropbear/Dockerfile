# One Dropbear release built from its tarball with the release's default options.
FROM debian:bookworm-slim@sha256:e67eeead736ff7bbe258ef088bff683635c561b1fcfefad0806c1df4ab49ce0e AS build
ARG VERSION
ARG SHA256
RUN apt-get update \
 && apt-get install -y --no-install-recommends build-essential bzip2 ca-certificates curl zlib1g-dev \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /src
RUN curl -fsSL --retry 3 -o dropbear.tar.bz2 "https://matt.ucc.asn.au/dropbear/releases/dropbear-${VERSION}.tar.bz2" \
 && echo "${SHA256}  dropbear.tar.bz2" | sha256sum -c - \
 && tar -xjf dropbear.tar.bz2 --strip-components=1 \
 && ./configure --prefix=/opt/dropbear \
 && make -j"$(nproc)" PROGRAMS="dropbear dropbearkey" \
 && make install PROGRAMS="dropbear dropbearkey"

# Dropbear has no SFTP server of its own. It starts /usr/libexec/sftp-server, which here is Debian's build of OpenSSH's.
FROM debian:bookworm-slim@sha256:e67eeead736ff7bbe258ef088bff683635c561b1fcfefad0806c1df4ab49ce0e
RUN apt-get update \
 && apt-get install -y --no-install-recommends openssh-sftp-server zlib1g \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /usr/libexec \
 && ln -s /usr/lib/openssh/sftp-server /usr/libexec/sftp-server \
 && useradd --create-home --shell /bin/bash darkraise \
 && install -d -m 0700 -o darkraise -g darkraise /home/darkraise/.ssh \
 && install -d -m 0700 /etc/dropbear
COPY --from=build /opt/dropbear /opt/dropbear
COPY entrypoint.sh /usr/local/bin/darkraise-entrypoint
RUN chmod 0755 /usr/local/bin/darkraise-entrypoint
ENTRYPOINT ["/usr/local/bin/darkraise-entrypoint"]
