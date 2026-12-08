**Fixed: the container image is interactive again.** The image did not serve the Blazor script (`_framework/blazor.web.js`), so its pages did not respond: the figures did not update as you typed, and buttons such as "Add from price list" did nothing. The release archives were not affected. The CI now checks that the image serves the script.

Also clearer Finnish in the JSP-IT Business Suite dashboard's numbers: the labels are in the plural, as in the other apps ("Lähetetyt, odottavat vastausta", "Vanhenevat 7 päivän sisällä", "Hyväksytyt tässä kuussa").

No new settings and no database changes. Pull the new image and restart the container.

Use `ghcr.io/jsp-it/quotation-calculator:0.5.1` (or `:0.5`), built for `linux/amd64` and `linux/arm64`. Check the downloads with `sha256sum -c SHA256SUMS --ignore-missing`.
