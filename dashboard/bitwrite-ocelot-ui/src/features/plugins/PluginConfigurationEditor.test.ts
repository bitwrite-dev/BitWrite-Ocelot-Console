import { describe, expect, it } from 'vitest'

import { isGatewayPluginGroup, supportsSchemaDrivenForm } from './PluginConfigurationEditor'

describe('isGatewayPluginGroup', () => {
  it.each([1, '1', 'Gateway', 'gateway', ' GATEWAY '])('recognizes Gateway group %s', value => {
    expect(isGatewayPluginGroup(value)).toBe(true)
  })

  it.each([0, 2, 'ServiceRoute', 'serviceroute', null, undefined])('does not recognize non-Gateway group %s', value => {
    expect(isGatewayPluginGroup(value)).toBe(false)
  })
})


describe('supportsSchemaDrivenForm', () => {
  it('supports scalar properties and string-valued maps such as response headers', () => {
    expect(supportsSchemaDrivenForm({
      type: 'object',
      additionalProperties: false,
      properties: {
        statusCode: { type: 'integer', minimum: 200, maximum: 599 },
        headers: {
          type: 'object',
          maxProperties: 32,
          propertyNames: { pattern: "^[!#$%&'*+.^_`|~0-9A-Za-z-]+$", minLength: 1, maxLength: 128 },
          additionalProperties: { type: 'string', maxLength: 1024 },
        },
      },
    })).toBe(true)
  })

  it('falls back to JSON for nested objects that are not string-valued maps', () => {
    expect(supportsSchemaDrivenForm({
      type: 'object',
      properties: {
        nested: { type: 'object', properties: { value: { type: 'string' } } },
      },
    })).toBe(false)
  })

  it('falls back to JSON when additional properties are unrestricted', () => {
    expect(supportsSchemaDrivenForm({
      type: 'object',
      additionalProperties: true,
      properties: { name: { type: 'string' } },
    })).toBe(false)
  })
})
