# The image of .github/scripts/check-new-font.sh: an Ubuntu whose FreeType loads
# the system's HarfBuzz when it reads a font, as 2.13 in 24.04 does not.

# Pinned by multi-platform index digest.
FROM ubuntu:26.04@sha256:a8417def3fc37c2d8cf513fe69ef871d415a45a27847779fae461c5047710edd

RUN apt-get update \
 && apt-get install -y --no-install-recommends \
      xvfb xauth x11-utils libx11-6 libice6 libsm6 libxi6 libxcursor1 libxext6 \
      libxrandr2 libfontconfig1 libharfbuzz0b fonts-dejavu-core fonts-ubuntu \
      '^libicu[0-9]+$' \
 && rm -rf /var/lib/apt/lists/*
