# Response Modifier Plugin

A proof-of-concept **ServiceRoute Runtime Plugin** for Ocelot 20.0.0.

The Plugin registers an ASP.NET Core `OnStarting` callback before continuing
the Ocelot pipeline. Once downstream processing has produced the response and
immediately before response headers are committed, it optionally overrides
the status code and configured response headers.

## Configuration

- `statusCode` (optional): replacement HTTP status code from 200 through 599.
- `headers` (optional): response headers to set. Hop-by-hop and body-framing
  headers such as `Content-Length` and `Content-Encoding` are rejected.
- The default configuration adds `X-BitWrite-Response-Modified: true` and
  preserves the downstream status code.

## Scope and limitations

This proof of concept modifies response status and headers only. It does not
rewrite or buffer the response body. The body stream remains untouched, so the
Plugin does not need to hold complete or streaming responses in memory. It
uses the existing route-aware Ocelot pipeline hook exposed by BitWrite and
does not modify or fork Ocelot.
