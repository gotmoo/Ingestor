# Ingestor.Plugin.AdData

Collects Active Directory user and computer data from one or more configured domains and loads the results into domain-specific ingestion tables before projecting them into staging and final tables.

See `plugin_contract.md` for the full configuration contract.

---

## What this plugin does

The plugin can collect:

- user objects through the `AdUser` collector
- computer objects through the `AdComputer` collector

For each collector, the plugin:

1. connects to the configured AD domains
2. retrieves LDAP attributes defined in the collector configuration
3. adds plugin-calculated fields
4. writes results to per-domain ingestion tables
5. projects ingestion rows into staging using configured SQL expressions
6. runs the collector merge procedure if all required domains succeeded

---

## Key behavior

- `PluginParameters` is owned by the plugin and parsed as raw JSON
- domains are defined once under `Domains`
- collectors decide which domains they use through `DomainIngestionTable`
- if a domain is missing from a collector`s `DomainIngestionTable`, it is skipped for that collector
- domain property overrides replace the default property list for that domain
- calculated properties are handled in the plugin
- staging projections are handled in SQL
- merge is evaluated independently for users and computers
- merge proceeds only if all domains marked `IsCritical = true` succeeded for that collector

---

## Authentication modes

Supported domain authentication values:

- `DefaultCredentials`
- `ExplicitUser`
- `Anonymous`

If `ExplicitUser` is used, the plugin expects secret references for:

- `UserName`
- `UserPassword`

---

## Certificate handling

If `IgnoreCertificateValidationErrors` is set to `true`, the plugin will ignore certificate validation failures during LDAP SSL/TLS connection setup.

This is intended for internal server-side use.

---

## Main configuration sections

The plugin expects these sections under `PluginParameters`:

- `Domains`
- `AdUser`
- `AdComputer`

### Domains

Defines connection details for each Active Directory domain, including:

- domain name
- DNS name
- search base
- LDAP protocol and port
- authentication mode
- optional secret references

### AdUser / AdComputer

Each collector defines:

- participating domains
- LDAP filter
- ingestion table mapping
- staging table
- final table
- merge procedure
- default properties
- calculated properties
- staging projection
- optional domain property overrides

---

## StagingProjection

`StagingProjection` maps staging columns to SQL expressions over ingestion columns.

Example:

```json
"StagingProjection": {
    "Domain": "[domain]",
    "Sid": "[objectSid]",
    "EmailAddress": "[mail]",
    "Enabled": "[enabled]"
}
```

This allows:

- renaming columns
- reusing the same ingestion column multiple times
- calling SQL scalar functions

---

## CalculatedProperties

`CalculatedProperties` defines fields the plugin calculates before writing to ingestion.

Example:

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

These are plugin-owned calculations and are separate from SQL staging projections.

---

## Notes

- use the minimum property set needed for ingestion and staging
- keep domain overrides explicit when a domain needs a smaller property set
- validate configuration carefully before scheduled runs
- if troubleshooting staging issues, consider enabling logging of generated staging projection SQL

For full details, use `plugin_contract.md`.