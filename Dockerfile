# Stage 1: compile Tailwind CSS
FROM node:22-alpine AS css-build
WORKDIR /src
COPY package.json package-lock.json ./
RUN npm ci
COPY Styles ./Styles
COPY Components ./Components
RUN npm run build:css

# Stage 2: publish .NET 10 app (restore after copying source so Blazor static web assets resolve)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dotnet-build
WORKDIR /src
COPY . .
COPY --from=css-build /src/wwwroot/css/app.css ./wwwroot/css/app.css
RUN dotnet publish ExPerT.csproj -c Release -o /app/publish \
    && test -f /app/publish/wwwroot/_framework/blazor.web.js

# Stage 3: production runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=dotnet-build /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
CMD ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} dotnet ExPerT.dll"]
