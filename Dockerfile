FROM mcr.microsoft.com/dotnet/sdk:11.0.100 AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY src/YardLedger.Domain/*.csproj src/YardLedger.Domain/packages.lock.json src/YardLedger.Domain/
COPY src/YardLedger.Application/*.csproj src/YardLedger.Application/packages.lock.json src/YardLedger.Application/
COPY src/YardLedger.Infrastructure/*.csproj src/YardLedger.Infrastructure/packages.lock.json src/YardLedger.Infrastructure/
COPY src/YardLedger.Api/*.csproj src/YardLedger.Api/packages.lock.json src/YardLedger.Api/
RUN dotnet restore src/YardLedger.Api/YardLedger.Api.csproj --locked-mode
COPY src/ src/
COPY scripts/Initialize-PdfFonts.sh scripts/Initialize-PdfFonts.sh
RUN bash scripts/Initialize-PdfFonts.sh
RUN dotnet publish src/YardLedger.Api/YardLedger.Api.csproj -c Release --no-restore -o /publish -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16 AS runtime
WORKDIR /app
COPY --from=build /publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "YardLedger.Api.dll"]
