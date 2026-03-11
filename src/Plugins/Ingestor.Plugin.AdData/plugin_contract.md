# AD Plugin Configuration Contract

## Purpose

The AD plugin collects Active Directory user and computer data from one or more configured domains and loads the results into domain-specific ingestion tables before projecting them into shared staging and final tables.

This document defines the configuration contract for the `AdData` source.

---

## Configuration Overview

The source configuration contains:

- top-level datasource settings
- plugin-specific settings under `PluginParameters`
- domain connection definitions
- collector definitions for:
    - `AdUser`
    - `AdComputer`

`PluginParameters` is treated as raw JSON owned by the plugin. The host does not interpret its structure.

---

## Top-Level Structure

```json
{
  "Name": "AdData",
  "Enabled": true,
  "PluginConfiguration": {
    "Domains": [],
    "AdUser": {},
    "AdComputer": {}
  },
  "Processing": {
    "ChunkSize": 5000
  },
  "Notifications": {}
}
```

---

## PluginParameters

### Domains

Defines all AD domains known to the plugin.

A domain entry may be referenced by one or more collectors.  
If a domain is not listed in a collector`s `DomainIngestionTable`, that domain is skipped for that collector.

### Example

```json
[
  {
    "Domain": "ANYMOO",
    "IsCritical": true,
    "DnsName": "anymoo.com",
    "SearchBase": "DC=anymoo,DC=com",
    "LdapPort": 636,
    "LdapProtocol": "LDAPS",
    "IgnoreCertificateValidationErrors": true,
    "Authentication": "DefaultCredentials"
  }
]
```

### Domain Properties

| Property                            | Required | Type | Description |
|-------------------------------------|---|---|---|
| `Domain`                            | Yes | string | Short identifier for the domain, used in logging and collector mappings. |
| `IsRequired`                        | Yes | boolean | If `true`, failure of this domain blocks merge for collectors that use it. |
| `DnsName`                           | Yes | string | DNS name of the domain or LDAP endpoint. |
| `SearchBase`                        | No | string | LDAP search base. If omitted, the plugin may discover the default naming context from RootDSE. |
| `LdapPort`                          | Yes | integer | LDAP/LDAPS port to connect to. |
| `LdapProtocol`                      | Yes | string | Supported values: `LDAP`, `LDAPS`. |
| `IgnoreCertificateValidationErrors` | No | boolean | If `true`, LDAPS certificate validation errors are ignored. Intended for internal use only. |
| `Authentication`                    | Yes | string | Supported values: `DefaultCredentials`, `ExplicitUser`, `Anonymous`. |
| `SecretReferences`                  | No | object | Secret references used when `Authentication` requires explicit credentials. |

### Authentication Values

| Value | Meaning                                                       |
|---|---------------------------------------------------------------|
| `DefaultCredentials` | Use the process or service account credentials.               |
| `ExplicitUser` | Resolve `UserName` and `UserPassword` from `SecretReferences`. |
| `Anonymous` | Bind anonymously.                                             |

### SecretReferences

Used for domain-specific secrets such as bind credentials.

### Example

```json
"SecretReferences": {
  "UserName": {
    "Provider": "JsonFile",
    "SourceName": "AdData",
    "SecretName": "OldUser"
  },
  "UserPassword": {
    "Provider": "CyberArk",
    "SourceName": "AdData",
    "SecretName": "OldUserPassword"
  }
}
```

When `Authentication` is `ExplicitUser`, the plugin expects:

- `SecretReferences.UserName`
- `SecretReferences.UserPassword`

---

## Collectors

The plugin supports two independent collectors:

- `AdUser`
- `AdComputer`

Each collector has its own:

- participating domains
- LDAP filter
- ingestion tables
- property definitions
- calculated properties
- staging projection
- merge procedure
- merge success evaluation

A failure in one collector does not automatically block the other collector.

---

## Collector Contract

Each collector supports the following settings.

### Example shape

```json
{
  "DomainIngestionTable": {
    "ANYMOO": "ingest_anymoo_users",
    "GA": "ingest_ga_users"
  },
  "LdapFilter": "(&(objectCategory=person)(objectClass=user))",
  "StagingTable": "AdUsers_loader",
  "FinalTable": "AdUsers",
  "MergeProcedure": "merge_AdUsers",
  "TruncateIngestion": true,
  "TruncateStaging": true,
  "RecreateIngestionTable": false,
  "DefaultProperties": {},
  "CalculatedProperties": {},
  "StagingProjection": {},
  "DomainOverrides": {}
}
```

### Collector Properties

| Property | Required | Type | Description |
|---|---|---|---|
| `DomainIngestionTable` | Yes | object | Map of domain name to ingestion table name. If a domain is missing, it is skipped for this collector. |
| `LdapFilter` | Yes | string | LDAP filter used to query objects for this collector. |
| `StagingTable` | Yes | string | Shared staging table for this collector. |
| `FinalTable` | Yes | string | Final table for this collector. |
| `MergeProcedure` | Yes | string | Stored procedure executed after staging load, if merge is allowed. |
| `TruncateIngestion` | No | boolean | Whether ingestion table truncation is requested for the first batch. |
| `TruncateStaging` | No | boolean | Whether staging table truncation is requested before staging load. |
| `RecreateIngestionTable` | No | boolean | Whether the ingestion table should be recreated. |
| `DefaultProperties` | Yes | object | Default LDAP property definitions for the collector. |
| `CalculatedProperties` | No | object | Plugin-calculated fields added to ingestion rows. |
| `StagingProjection` | Yes | object | Maps staging column names to SQL expressions over ingestion columns. |
| `DomainOverrides` | No | object | Per-domain replacement property definitions. |

---

## DefaultProperties

Defines the LDAP attributes to retrieve for the collector and their ingestion data types.

### Format

```json
"DefaultProperties": {
  "objectSid": "string",
  "whenCreated": "datetime",
  "userAccountControl": "int32"
}
```

### Semantics

- keys are LDAP attribute names
- values are ingestion column types
- ingestion table columns use these names directly
- the plugin requests these attributes from LDAP

### Supported Type Names

The plugin should support at least:

- `string`
- `datetime`
- `datetimeoffset`
- `bool`
- `int16`
- `int32`
- `int64`
- `guid`
- `double`
- `decimal`

If a property type is omitted in future extensions, it should default to `string`.

---

## DomainOverrides

Overrides replace the collector`s `DefaultProperties` for a specific domain.

This is replacement, not merge.

### Example

```json
"DomainOverrides": {
  "GA": {
    "DomainProperties": {
      "objectSid": "string",
      "sAMAccountName": "string",
      "whenCreated": "datetime"
    }
  }
}
```

### Semantics

If a domain has an override:

- the collector uses `DomainProperties`
- the collector does not merge missing properties from `DefaultProperties`

This allows a domain to use a smaller or different property set than the default.

---

## CalculatedProperties

Defines ingestion columns that are calculated by the plugin before writing rows to the ingestion table.

These are not LDAP attributes and are not SQL-side staging expressions.

### Example

```json
"CalculatedProperties": {
  "domain": {
    "Function": "GetDomain"
  },
  "enabled": {
    "Function": "IsEnabled"
  }
}
```

### Semantics

- keys are the ingestion column names to create
- `Function` identifies a built-in plugin function
- output types are inferred from the function definition in the plugin
- unknown functions are a configuration error
- function validation should fail fast during plugin startup or collector initialization

### Allowed Functions

The plugin should validate function names against a fixed supported set.

Current expected functions include:

| Function | Output Type | Description |
|---|---|---|
| `GetDomain` | string | Returns the configured domain identifier for the current domain. |
| `IsEnabled` | bool | Derives enabled/disabled state from AD attributes such as `userAccountControl`. |

If a function name is not recognized, the plugin should stop with a clear configuration error.

---

## StagingProjection

Defines how rows are projected from the ingestion table into the staging table.

This is a target-oriented SQL projection:

- key = staging column name
- value = SQL expression referencing ingestion columns

### Example

```json
"StagingProjection": {
  "Domain": "[domain]",
  "Sid": "[objectSid]",
  "EmailAddress": "[mail]",
  "Mail": "[mail]",
  "HomedriveServer": "dbo.fn_GetHomedriveServer([homeDirectory])",
  "Enabled": "[enabled]"
}
```

### Semantics

- ingestion columns are referenced with square brackets, for example:
    - `[mail]`
    - `[objectSid]`
    - `[homeDirectory]`
- projection is used to generate an `INSERT INTO ... SELECT ...` statement
- one ingestion column may be mapped to multiple staging columns
- SQL scalar functions are allowed
- the plugin must only generate projections against columns that actually exist in the effective ingestion schema for that domain and collector

### Validation Rules

Before generating projection SQL, the plugin should validate that all referenced ingestion columns exist for the effective collector/domain schema, including:

- domain-replaced properties
- calculated properties
- metadata columns added by the plugin

If a projection references a missing column, it should fail with a clear error before executing SQL.

---

## Merge Rules

Merge is evaluated independently per collector.

### Policy

A collector may merge if:

- all domains used by that collector with `IsRequired = true` succeeded

A collector may still merge if:

- one or more non-critical domains failed

### Domain Participation

A domain participates in a collector only if it appears in that collector`s `DomainIngestionTable`.

### Examples

- `OLD` omitted from `AdUser.DomainIngestionTable` -> skipped for `AdUser`
- `GA` omitted from `AdComputer.DomainIngestionTable` -> skipped for `AdComputer`

---

## Certificate Validation

`IgnoreCertificateValidationErrors` controls whether certificate validation failures should be ignored during LDAP SSL/TLS connection setup.

### Intended behavior

If set to `true`, the plugin should not fail collection because of certificate validation issues such as:

- self-signed certificate
- untrusted issuer
- expired certificate
- hostname mismatch
- invalid chain

This option is intended for internal server-side use.

---

## Error Handling Expectations

The plugin should fail fast with clear validation messages for configuration issues such as:

- unknown `Authentication` value
- unsupported `LdapProtocol`
- missing required secret references for `ExplicitUser`
- unknown calculated function name
- invalid property type name
- invalid `StagingProjection` references
- required domain missing connection settings
- malformed collector configuration

---

## Logging Expectations

The plugin may optionally support logging of generated staging projection SQL for troubleshooting.

Suggested options:

```json
{
  "LogStagingProjectionSql": true
}
```

or a richer form such as:

```json
{
"StagingProjectionSqlLogging": "OnError"
}
```

Suggested modes:

- `Off`
- `OnError`
- `Always`

If enabled, the plugin should log enough detail to troubleshoot staging failures, including:

- collector name
- domain name
- target staging table
- generated SQL

---

## Recommended Configuration Notes

- Use `DefaultCredentials` where possible.
- Use `ExplicitUser` only when a domain requires a dedicated bind account.
- Keep `DefaultProperties` to the minimum needed for ingestion and projection.
- Use `DomainOverrides` when a domain needs a reduced or custom property set.
- Keep `CalculatedProperties` limited to plugin-owned logic.
- Use `StagingProjection` for SQL-side renaming, duplication, and SQL scalar functions.
- Validate config changes before scheduled runs.

---

## Example Collector Intent

### AdUser

Collects AD user objects using a user LDAP filter and writes them to domain-specific user ingestion tables before projecting them into user staging and final tables.

### AdComputer

Collects AD computer objects using a computer LDAP filter and writes them to domain-specific computer ingestion tables before projecting them into computer staging and final tables.

---

## Notes

- `PluginParameters` is plugin-owned raw JSON.
- The host should not interpret collector-specific settings.
- Collector definitions are intentionally explicit, even where some repetition exists, because users and computers are separate collection processes.