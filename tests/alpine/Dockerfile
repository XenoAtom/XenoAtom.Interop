FROM alpine:3.25

# Install .NET 10 SDK, Alpine 3.25 native runtime libraries matching the generated bindings,
# and lightweight build/module tools (depmod, gcc, binutils, git) used by real-world tests.
RUN apk add --no-cache \
    dotnet10-sdk \
    icu-libs \
    libdrm \
    mesa-gbm \
    mesa-dri-gallium \
    mesa-vulkan-swrast \
    vulkan-loader \
    vulkan-tools \
    kmod \
    kmod-libs \
    libgit2 \
    sqlite-libs \
    zlib \
    shaderc \
    harfbuzz \
    harfbuzz-dev \
    git \
    bash \
    gcc \
    musl-dev \
    binutils

ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    XENOATOM_INTEROP_ALPINE_TEST=1

WORKDIR /repo
