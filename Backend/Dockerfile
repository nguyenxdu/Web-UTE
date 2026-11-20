# =====================================================================
# PLATFORM-SHOCK AI – image chạy backend + phục vụ frontend tĩnh.
# Build context = thư mục gốc repo (để copy được frontend):
#   docker build -f Backend/Dockerfile -t platform-shock-ai .
# =====================================================================

# ---- Stage 1: build & publish ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore riêng để tận dụng cache layer khi chỉ sửa code
COPY Backend/src/PlatformShock.Api/PlatformShock.Api.csproj Backend/src/PlatformShock.Api/
RUN dotnet restore Backend/src/PlatformShock.Api/PlatformShock.Api.csproj
COPY Backend/src/ Backend/src/
RUN dotnet publish Backend/src/PlatformShock.Api/PlatformShock.Api.csproj -c Release -o /app/publish --no-restore

# ---- Stage 2: runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# Frontend (chỉ file html/js/css)
COPY index.html flow.html app.js data.js styles.css /app/frontend/
RUN mkdir -p /app/data && chown -R $APP_UID /app/data

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    ConnectionStrings__Default="Data Source=/app/data/platformshock.db" \
    Frontend__Path=/app/frontend

# Chạy bằng user không phải root (có sẵn trong image .NET)
USER $APP_UID
EXPOSE 8080
VOLUME ["/app/data"]
ENTRYPOINT ["dotnet", "PlatformShock.Api.dll"]
