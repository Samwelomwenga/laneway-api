FROM mcr.microsoft.com/dotnet/sdk:10.0-noble@sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa AS build
ENV HUSKY=0
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props global.json Laneway.Api.csproj ./
RUN dotnet restore Laneway.Api.csproj
COPY . .
ARG VERSION=0.0.0-pr
RUN dotnet publish Laneway.Api.csproj --no-restore -c Release -o /app/publish -p:UseAppHost=false -p:Version=$VERSION

FROM build AS migrations
RUN dotnet tool restore \
    && CONNECTIONSTRINGS__DEFAULTCONNECTION='Host=localhost;Database=laneway' \
       dotnet ef migrations bundle --project Laneway.Api.csproj --configuration Release --output /app/efbundle

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra@sha256:d423e62cc92855b5bfcd0ddde7d03d11731d5e689ec82f7e93a1756302a400a8
WORKDIR /app
COPY --from=build /app/publish .
COPY --from=migrations /app/efbundle /app/efbundle
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Laneway.Api.dll"]
