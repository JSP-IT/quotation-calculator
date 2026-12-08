Clearer Finnish in the JSP-IT Business Suite dashboard's numbers: the labels are in the plural, as in the other apps ("Lähetetyt, odottavat vastausta", "Vanhenevat 7 päivän sisällä", "Hyväksytyt tässä kuussa").

Nothing else changes: no new settings and no database changes. Pull the new image and restart the container.

Use `ghcr.io/jsp-it/quotation-calculator:0.5.1` (or `:0.5`), built for `linux/amd64` and `linux/arm64`. Check the downloads with `sha256sum -c SHA256SUMS --ignore-missing`.
