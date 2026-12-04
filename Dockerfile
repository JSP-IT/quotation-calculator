# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/QuotationCalculator.Core/QuotationCalculator.Core.csproj src/QuotationCalculator.Core/
COPY src/QuotationCalculator.Web/QuotationCalculator.Web.csproj src/QuotationCalculator.Web/
RUN dotnet restore src/QuotationCalculator.Web/QuotationCalculator.Web.csproj
COPY src/ src/
RUN dotnet publish src/QuotationCalculator.Web/QuotationCalculator.Web.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
RUN mkdir -p /data && chown "$APP_UID" /data && chmod 700 /data
ENV QuotationCalculator__DataDirectory=/data \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
USER $APP_UID
VOLUME ["/data"]
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health HTTP/1.0\r\nHost: localhost\r\n\r\n' >&3 && grep -q '^ok' <&3"]
ENTRYPOINT ["dotnet", "QuotationCalculator.Web.dll"]
