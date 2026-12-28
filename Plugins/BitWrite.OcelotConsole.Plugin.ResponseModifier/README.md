# Response Modifier Plugin

A proof-of-concept **ServiceRoute Runtime Plugin** for Ocelot 20.0.0.

The Plugin waits for its selected Route's downstream pipeline to finish, then
uses BitWrite's host-provided response-metadata contract to replace the
branch-local downstream status code and configured headers. Ocelot's existing
multiplexing step then carries the modified downstream response into the
client response. The Plugin does not depend on Ocelot types.

## Configuration

- `statusCode` (optional): replacement HTTP status code from 200 through 599.
- `headers` (optional): response headers to set. Hop-by-hop and body-framing
  headers such as `Content-Length` and `Content-Encoding` are rejected.
- The default configuration adds `X-BitWrite-Response-Modified: true` and
  preserves the downstream status code.

## Scope and limitations

This proof of concept modifies response status and headers only. It does not
rewrite or buffer the response body. The body stream and downstream content
remain untouched. It uses the existing Route-aware Ocelot pipeline hook and
BitWrite's host-neutral response metadata contract; it does not modify or
fork Ocelot.
