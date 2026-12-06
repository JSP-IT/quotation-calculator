# syntax=docker/dockerfile:1

# The build stage runs on the build machine and publishes for the target architecture, so multi-arch images need no
# emulation: the runtime stage only copies files.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/QuotationCalculator.Core/QuotationCalculator.Core.csproj src/QuotationCalculator.Core/
COPY src/QuotationCalculator.Web/QuotationCalculator.Web.csproj src/QuotationCalculator.Web/
RUN dotnet restore src/QuotationCalculator.Web/QuotationCalculator.Web.csproj -a "$TARGETARCH"
COPY src/ src/
RUN dotnet publish src/QuotationCalculator.Web/QuotationCalculator.Web.csproj -c Release -o /app --no-restore -a "$TARGETARCH" \
      --self-contained false /p:UseAppHost=false \
 && mkdir -p /data && chmod 700 /data

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
# The data directory belongs to the non-root app user (APP_UID 1654 in the .NET images).
COPY --from=build --chown=1654:1654 /data /data
ENV QuotationCalculator__DataDirectory=/data \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
USER $APP_UID
VOLUME ["/data"]
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n' >&3 && grep -q '^ok' <&3"]
ENTRYPOINT ["dotnet", "QuotationCalculator.Web.dll"]
