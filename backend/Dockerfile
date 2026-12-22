# SDK image: compiler and NuGet. This stage is not the running container.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Project file first so restore is reused when only source changes.
COPY Dashop.Api.csproj ./
RUN dotnet restore Dashop.Api.csproj

# API source. Tests are left out by .dockerignore.
COPY . ./
# Release build, framework-dependent. The process is `dotnet Dashop.Api.dll`.
RUN dotnet publish Dashop.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Runtime image: ASP.NET only. It listens on 8080 and defines user app (uid 1654).
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
COPY --from=build /app/publish ./
COPY docker-entrypoint.sh ./
RUN sed -i 's/\r$//' /app/docker-entrypoint.sh \
    && chmod +x /app/docker-entrypoint.sh
EXPOSE 8080
ENTRYPOINT ["/app/docker-entrypoint.sh"]
