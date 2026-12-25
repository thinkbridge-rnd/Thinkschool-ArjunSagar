# Deployment runbook

For zsh, in `Day17/piece1`. Every block can be pasted as it is; there is nothing to fill in. Later blocks look their values up
again, so a new terminal only needs block 0. **Stop at the first check that does not print `OK`.**

The current revision `quotesapi--0000002` keeps all public traffic until step 6, and stays available afterwards.

## 0. Session

```sh
RG=thinkschool-rg
ACR=acrquotesapimfrk4hsbtrzgk.azurecr.io
OLD=quotesapi--0000002
NEW=quotesapi--day17
DEMO_EMAIL=demo@quotes.example
APP_ID=$(az ad app list --display-name quotesapi-week1 --query '[0].appId' -o tsv)
TENANT=$(az account show --query tenantId -o tsv)
API_HOST=$(az containerapp show -g $RG -n quotesapi --query properties.configuration.ingress.fqdn -o tsv)
az acr login -n acrquotesapimfrk4hsbtrzgk
```

## 1. App registration for the API

It is the token's audience. No secret is created. Token version 2 matters: a v1 token has another issuer and audience.

```sh
az provider register --namespace Microsoft.Web --wait
APP_ID=$(az ad app create --display-name quotesapi-week1 --sign-in-audience AzureADMyOrg --requested-access-token-version 2 --query appId -o tsv)
az ad app update --id $APP_ID --identifier-uris api://$APP_ID
az ad sp create --id $APP_ID -o none
[[ $(az ad app credential list --id $APP_ID --query 'length(@)' -o tsv) == 0 ]] && echo "OK no credentials" || echo "STOP"
```

## 2. Images

The running image keeps its own tag, `azd-deploy-1796981623`.

```sh
dotnet publish QuotesGateway --os linux --arch x64 -c Release /t:PublishContainer -p:ContainerRegistry=$ACR -p:ContainerImageTag=day17
dotnet publish QuotesApi --os linux --arch x64 -c Release /t:PublishContainer -p:ContainerRegistry=$ACR -p:ContainerRepository=quotes-api/api-quotes-dev -p:ContainerImageTag=day17
az acr repository show-tags -n acrquotesapimfrk4hsbtrzgk --repository quotes-api/api-quotes-dev -o tsv | grep -qx azd-deploy-1796981623 && echo "OK old image kept" || echo "STOP"
```

## 3. Static Web App, gateway and identities

The template does not contain `quotesapi`. Read the preview before running the second command.

```sh
az deployment group what-if -g $RG -f infra/main.bicep -p apiAudience=$APP_ID -p gatewayImage=$ACR/quotes-gateway:day17
```

```sh
az deployment group create -g $RG -n day17 -f infra/main.bicep -p apiAudience=$APP_ID -p gatewayImage=$ACR/quotes-gateway:day17 --query properties.outputs
```

The real gateway address must be the one the Angular build calls and the one its Content-Security-Policy allows:

```sh
GW=https://$(az containerapp show -g $RG -n quotes-gateway --query properties.configuration.ingress.fqdn -o tsv)
grep -qF "'$GW'" QuotesWeb/src/environments/environment.production.ts && grep -qF "connect-src 'self' $GW;" QuotesWeb/public/staticwebapp.config.json && echo "OK $GW" || echo "STOP: update both files, then rebuild and retest"
```

## 4. New API revision without public traffic

First pin the traffic to the old revision, so the new one cannot receive any by itself.

```sh
az containerapp revision set-mode -g $RG -n quotesapi --mode multiple -o none
az containerapp ingress traffic set -g $RG -n quotesapi --revision-weight "${OLD}=100" -o none
[[ $(az containerapp show -g $RG -n quotesapi --query "properties.configuration.ingress.traffic[?weight==\`100\`].revisionName" -o tsv) == $OLD ]] && echo "OK pinned" || echo "STOP"
```

The demo password is generated into the macOS Keychain (item `quotes-demo`) and never shown:

```sh
PW=$(openssl rand -hex 16); printf 'add-generic-password -U -a %s -s quotes-demo -w "%s"\n' $DEMO_EMAIL "$PW" | security -i
```

```sh
HASH=$(printf %s "$PW" | htpasswd -niBC 12 demo | cut -d: -f2 | head -1); unset PW
[[ ${#HASH} == 60 ]] && echo "OK hash" || echo "STOP"
```

```sh
PRINCIPAL=$(az identity show -g $RG -n id-quotes-gateway --query principalId -o tsv)
az containerapp secret set -g $RG -n quotesapi --secrets "demo-password-hash=$HASH" -o none; unset HASH
az containerapp update -g $RG -n quotesapi --revision-suffix day17 --image $ACR/quotes-api/api-quotes-dev:day17 --set-env-vars Gateway__TenantId=$TENANT Gateway__Audience=$APP_ID Gateway__PrincipalId=$PRINCIPAL Demo__Email=$DEMO_EMAIL Demo__PasswordHash=secretref:demo-password-hash -o none
```

## 5. Prove Managed Identity before replacing anything

Point the gateway (which no site uses yet) at the new revision's own address. The new API validates the real token's signature,
issuer, audience, lifetime and caller, and logs those values, never the token.

```sh
NEW_HOST=$(az containerapp revision show -g $RG -n quotesapi --revision $NEW --query properties.fqdn -o tsv)
az containerapp update -g $RG -n quotes-gateway --set-env-vars Gateway__ApiBaseUrl=https://$NEW_HOST -o none
GW=https://$(az containerapp show -g $RG -n quotes-gateway --query properties.configuration.ingress.fqdn -o tsv)
sleep 60 # until the gateway's own old revision is gone; before that, it still answers from the old API
[[ $(curl -s -m 120 -o /dev/null -w '%{http_code}' "https://$NEW_HOST/api/quotes") == 401 ]] && echo "OK direct call without a token refused" || echo "STOP"
[[ $(curl -s -m 120 -o /dev/null -w '%{http_code}' "$GW/api/quotes") == 200 ]] && echo "OK through the gateway" || echo "STOP"
```

```sh
PRINCIPAL=$(az identity show -g $RG -n id-quotes-gateway --query principalId -o tsv)
LINE=$(az containerapp logs show -g $RG -n quotesapi --revision $NEW --type console --tail 300 --format text | grep -F "Gateway token accepted" | tail -1)
[[ $LINE == *"https://login.microsoftonline.com/$TENANT/v2.0"* && $LINE == *$APP_ID* && $LINE == *$PRINCIPAL* ]] && echo "OK issuer, audience and caller" || echo "STOP"
```

On a `STOP`, the old revision is still serving everyone: read the same log for "Gateway token rejected" and the reason.

## 6. Switch

The new revision has its own temporary database file. The old revision's database cannot be carried over: it exists only while
its container runs, and its contents were never inspected (an empty quotes list says nothing about users, collections, refresh
tokens or deleted quotes). `0` here means no container is running, so no database file exists; for any other number, stop and decide first.

```sh
[[ $(az containerapp replica list -g $RG -n quotesapi --revision $OLD --query 'length(@)' -o tsv) == 0 ]] && echo "OK no running database" || echo "STOP"
```

From the next command on, direct calls to the Week-1 URL need a user token (sign in at `/api/auth/login`, which stays open);
without one they get 401, also for the reads that used to be public.
Before and after, `docs/day17-task1/07-live/live-check.mjs` checks every endpoint directly and through the gateway.

```sh
az containerapp ingress traffic set -g $RG -n quotesapi --revision-weight "${NEW}=100" -o none
az containerapp update -g $RG -n quotes-gateway --set-env-vars Gateway__ApiBaseUrl=https://$API_HOST -o none
GW=https://$(az containerapp show -g $RG -n quotes-gateway --query properties.configuration.ingress.fqdn -o tsv)
[[ $(curl -s -m 120 -o /dev/null -w '%{http_code}' "https://$API_HOST/api/quotes") == 401 ]] && echo "OK Week-1 URL protected" || echo "STOP"
[[ $(curl -s -m 120 -o /dev/null -w '%{http_code}' "$GW/api/quotes") == 200 ]] && echo "OK through the gateway" || echo "STOP"
```

Then, once the old revision has no running container again, close its own address, which would still answer without a token.
It stays stored and can be reactivated.

```sh
az containerapp revision deactivate -g $RG -n quotesapi --revision $OLD -o none
az containerapp revision list -g $RG -n quotesapi --all --query '[].{revision:name,active:properties.active,traffic:properties.trafficWeight}' -o table
```

## 7. Allow the workflow to publish

These are public identifiers, so variables and not secrets. Until the last one is set, the deploy job is skipped, also after a merge.

```sh
gh variable set DAY17_AZURE_CLIENT_ID --body "$(az identity show -g $RG -n id-github-quotesweb --query clientId -o tsv)"
gh variable set DAY17_AZURE_TENANT_ID --body "$TENANT"
gh variable set DAY17_AZURE_SUBSCRIPTION_ID --body "$(az account show --query id -o tsv)"
gh variable set DAY17_DEPLOY_ENABLED --body true
```

Then merge to `main`. If it was merged earlier: `gh workflow run day17-swa.yml --ref main`.

## Rollback of the API

The old revision, with its image and settings, serves the Week-1 URL publicly again. The site keeps working for reading, but nobody can sign in.

```sh
az containerapp revision activate -g $RG -n quotesapi --revision $OLD -o none
az containerapp ingress traffic set -g $RG -n quotesapi --revision-weight "${OLD}=100" -o none
```

## Removing everything Day 17 added

After the API rollback only: these commands delete resources.

```sh
gh variable set DAY17_DEPLOY_ENABLED --body false
az containerapp revision deactivate -g $RG -n quotesapi --revision $NEW -o none
az staticwebapp delete -g $RG -n swa-quotesweb --yes
az containerapp delete -g $RG -n quotes-gateway --yes
for NAME in id-quotes-gateway id-github-quotesweb; do az role assignment delete --ids $(az role assignment list --all --assignee $(az identity show -g $RG -n $NAME --query principalId -o tsv) --query '[].id' -o tsv); az identity delete -g $RG -n $NAME; done
az role definition delete --name 'Static Web App Deployer (thinkschool-rg)' --scope $(az group show -n $RG --query id -o tsv)
az ad app delete --id $APP_ID
```
