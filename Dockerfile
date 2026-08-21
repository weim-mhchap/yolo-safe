# escape=`
FROM mcr.microsoft.com/dotnet/sdk:9.0-windowsservercore-ltsc2022 AS build
SHELL ["powershell", "-NoLogo", "-NoProfile", "-Command", "$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue';"]
ARG NODE_VERSION=22.23.2
RUN Invoke-WebRequest "https://nodejs.org/dist/v$env:NODE_VERSION/node-v$env:NODE_VERSION-win-x64.zip" -OutFile C:\node.zip; `
    Expand-Archive C:\node.zip C:\node-dist; `
    Move-Item "C:\node-dist\node-v$env:NODE_VERSION-win-x64" C:\node; `
    Remove-Item C:\node.zip; `
    Remove-Item C:\node-dist
ENV PATH="C:\node;${PATH}"

WORKDIR C:\web
COPY src\YoloSafe.Web\package.json src\YoloSafe.Web\pnpm-lock.yaml src\YoloSafe.Web\pnpm-workspace.yaml ./
RUN corepack enable; pnpm install --frozen-lockfile
COPY src\YoloSafe.Web\ ./
RUN pnpm run build

WORKDIR C:\src
COPY . .
RUN dotnet restore .\src\YoloSafe.Server\YoloSafe.Server.csproj
RUN dotnet publish .\src\YoloSafe.Server\YoloSafe.Server.csproj -c Release --no-restore -o C:\publish
COPY --from=build C:\web\dist C:\publish\wwwroot

FROM mcr.microsoft.com/dotnet/aspnet:9.0-windowsservercore-ltsc2022 AS runtime
WORKDIR C:\app
COPY --from=build C:\publish .
RUN New-Item -ItemType Directory -Force C:\app\Data, C:\app\Models | Out-Null
ENV ASPNETCORE_URLS=http://+:5080 `
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 5080
ENTRYPOINT ["dotnet", "YoloSafe.Server.dll"]
