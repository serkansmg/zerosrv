# The ZeroTier controller. ZeroTier is installed inside this image, from its own repository.
FROM debian:trixie-slim
COPY --from=smgteknik/zerosrv:2.2.1 /controller /usr/local/bin
RUN install-zerotier 1.16.2
HEALTHCHECK CMD ["controller-health"]
CMD ["controller"]
