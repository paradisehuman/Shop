FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY FakePayments.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
# A new volume takes over the owner of this folder. Otherwise the app, which is not root, could not write to it.
RUN mkdir /data && chown $APP_UID /data
ENV DataFolder=/data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "FakePayments.dll"]
