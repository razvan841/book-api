FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY src/BookApi/BookApi.csproj src/BookApi/
# Only the native files for this system. With those for all systems, the image is hundreds of megabytes larger.
RUN dotnet restore src/BookApi --use-current-runtime
# In its own step, so a change in the code does not download the model again.
RUN dotnet build src/BookApi --no-restore -t:DownloadBookEncoder
COPY src/BookApi/ src/BookApi/
RUN dotnet publish src/BookApi -c Release -o /app --no-restore --use-current-runtime --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Built-in non-root user of the .NET images.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "BookApi.dll"]
