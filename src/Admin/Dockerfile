###############################################
#           Node.js build stage               #
###############################################
FROM --platform=$BUILDPLATFORM node:24-alpine3.24 AS node-build

# The Corepack bundled with Node can't run pnpm 12, so pin a known-good Corepack.
RUN npm install --global --ignore-scripts corepack@0.37.0

WORKDIR /app
COPY src/Admin/package.json src/Admin/pnpm-lock.yaml src/Admin/pnpm-workspace.yaml ./
COPY /src/Admin/ .
RUN corepack pnpm install --frozen-lockfile
RUN corepack pnpm run build

###############################################
#                 Build stage                 #
###############################################
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine3.24 AS build

# Docker buildx supplies the value for this arg
ARG TARGETPLATFORM

# Determine proper runtime value for .NET
RUN if [ "$TARGETPLATFORM" = "linux/amd64" ]; then \
  RID=linux-musl-x64 ; \
  elif [ "$TARGETPLATFORM" = "linux/arm64" ]; then \
  RID=linux-musl-arm64 ; \
  elif [ "$TARGETPLATFORM" = "linux/arm/v7" ]; then \
  RID=linux-musl-arm ; \
  fi \
  && echo "RID=$RID" > /tmp/rid.txt

# Copy required project files
WORKDIR /source
COPY . ./

# Restore project dependencies and tools
WORKDIR /source/src/Admin
RUN . /tmp/rid.txt && dotnet restore -r $RID

# Build project
RUN . /tmp/rid.txt && dotnet publish \
  -c release \
  --no-restore \
  --self-contained \
  /p:PublishSingleFile=true \
  -r $RID \
  -o out

###############################################
#                  App stage                  #
###############################################
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine3.24

ARG TARGETPLATFORM
LABEL com.bitwarden.product="bitwarden"
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:5000
ENV SSL_CERT_DIR=/etc/bitwarden/ca-certificates
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false
EXPOSE 5000

RUN apk add --no-cache \
  icu-libs \
  tzdata \
  krb5 \
  shadow \
  && apk add --no-cache --repository=http://dl-cdn.alpinelinux.org/alpine/edge/community gosu

# Copy app from the build stage
WORKDIR /app
COPY --from=build /source/src/Admin/out /app
COPY --from=node-build /app/wwwroot /app/wwwroot
COPY ./src/Admin/entrypoint.sh /entrypoint.sh
RUN chmod +x /entrypoint.sh
HEALTHCHECK CMD wget -Y off --quiet --tries=1 --output-document=/dev/null http://localhost:5000/alive || exit 1

ENTRYPOINT ["/entrypoint.sh"]
