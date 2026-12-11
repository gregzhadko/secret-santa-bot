FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY SecretSanta/SecretSanta.csproj SecretSanta/
RUN dotnet restore SecretSanta/SecretSanta.csproj
COPY SecretSanta/ SecretSanta/
RUN dotnet publish SecretSanta/SecretSanta.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:11.0-alpine
WORKDIR /app
COPY --from=build /app .
ENV DATA_PATH=/data/state.json
VOLUME /data
ENTRYPOINT ["dotnet", "SecretSanta.dll"]
