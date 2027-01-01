# Build image for QKeyhold: the .NET SDK, git, Xvfb, the X11 libraries
# Avalonia loads and Semgrep at the version CI installs. compose.yaml mounts the
# working tree at run time; nothing from it is baked in.

# Pinned by multi-platform index digest. The version matches global.json.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60

# xvfb, xauth: xvfb-run. x11-utils: xwininfo in check-bundle.sh. The lib
# packages: Avalonia's X11 backend and Skia's font lookup. python3-venv: Semgrep.
# acl: setfacl, with which tests make access lists. dbus-daemon: a bus of the tests alone.
# fontconfig, fc-cache: without a font cache in the image, the program builds one
# in its home folder, and writes an error to stderr where that is read-only.
RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      git xvfb xauth x11-utils libx11-6 libice6 libsm6 libxi6 libxcursor1 libxext6 \
      libxrandr2 libfontconfig1 fontconfig fonts-dejavu-core \
      python3 python3-venv acl dbus-daemon \
 && fc-cache -f \
 && rm -rf /var/lib/apt/lists/*

COPY scripts/install-tools.sh scripts/semgrep-requirements.txt scripts/tools.env /tmp/setup/
RUN /tmp/setup/install-tools.sh /usr/local/bin && rm -rf /tmp/setup

# World-writable so the container can run as the caller's uid.
ENV HOME=/opt/qkeyhold \
    NUGET_PACKAGES=/opt/qkeyhold/.nuget/packages \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    AVALONIA_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1

RUN mkdir -p /opt/qkeyhold/.nuget/packages && chmod -R a+rwX /opt/qkeyhold

WORKDIR /work
