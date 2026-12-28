# ZeroSrv paneli. Derleme bağlamı depo köküdür.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY src/ src/
# .NET çalışma zamanı dosyanın içinde; son imajda ayrıca .NET yok.
RUN dotnet publish src/ZeroSrv.Web -c Release -a $TARGETARCH --self-contained -p:PublishSingleFile=true -p:DebugType=none -o /app --nologo \
    && mv /app/ZeroSrv.Web /app/zerosrv && mkdir /empty

# Kabuk ve paket yöneticisi yok. "extra": Türkçe için ICU ve saat dilimleri.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=build /app .
# Controller'ın betikleri (ZeroTier'in kendisi değil): kökteki Dockerfile bunları kopyalar.
COPY deploy/controller /controller
COPY --from=build --chown=1654:1654 /empty /data
ENV DataDirectory=/data Controller__Url=http://controller:9993 Controller__TokenFile=/data/controller/authtoken.secret \
    Controller__DataDirectory=/data/controller Controller__RestoreDirectory=/data/restore Import__Owner=1654
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_EnableDiagnostics=0 PATH=/app:/usr/bin:/bin
USER 1654
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=12s --start-period=20s --start-interval=2s CMD ["zerosrv", "health"]
ENTRYPOINT ["zerosrv"]
