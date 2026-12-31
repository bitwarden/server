# I need a provider with clients I can log in to

> Setting up a provider by hand means creating it, completing its setup and then adding each client organization.

## Quick start

```bash
dotnet run -- preset --name provider.msp --mangle
```

## What you get

A Managed Service Provider with one Provider Admin, a client on the Teams plan and a client on the Enterprise plan. Each client has its own members and vault items. The admin's email and each client owner's email are printed in the CLI output, password `asdfasdfasdf`. See [presets.md](../presets.md#provider) for the full contents.

The provider has no Stripe customer or subscription.

## Who this is for

Engineers working on the Provider Portal, or on how a provider gets access to its client organizations.

## Variations

Use the `provider` command when you need service users, extra admins, a different number of clients, a Business Unit or a Reseller:

| Scenario                                                 | Command                                                                                                                |
| -------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| MSP with service users and a second admin                | `dotnet run -- provider --name "Acme MSP" --domain acme-msp.example --clients 2 --service-users 3 --admins 1 --mangle` |
| Business Unit with clients                               | `dotnet run -- provider --type business-unit --name "Acme BU" --domain acme-bu.example --clients 2 --mangle`           |
| Reseller with clients, which has no members to log in as | `dotnet run -- provider --type reseller --name "Acme Reseller" --domain acme-reseller.example --clients 2 --mangle`    |

See the [SeederUtility reference](../../../../SeederUtility/README.md) for all `provider` flags.
