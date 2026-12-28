# Response Modifier Plugin

A proof-of-concept **ServiceRoute Runtime Plugin** for Ocelot 20.0.0.

The Plugin demonstrates response processing after the downstream pipeline has
completed. It buffers the response body while Ocelot executes, then optionally
overrides the status code and applies configured response headers before
copying the original body to the client.

## Configuration

- `statusCode` (optional): replacement HTTP status code from 200 through 599.
- `headers` (optional): response headers to set. Hop-by-hop and body-framing
  headers such as `Content-Length` and `Content-Encoding` are rejected.
- The default configuration adds `X-BitWrite-Response-Modified: true` and
  preserves the downstream status code.

## Scope and limitations

This is a proof of concept for status and response-header modification only.
It does not rewrite the response body. Buffering means the full response is
held in memory until Ocelot finishes; do not enable this Plugin for unbounded
or streaming responses. It uses the supported Ocelot pipeline hook exposed by
BitWrite and does not modify or fork Ocelot.
