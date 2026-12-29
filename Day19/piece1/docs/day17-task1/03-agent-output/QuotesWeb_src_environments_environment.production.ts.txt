/**
 * Production: the public gateway, which adds its managed identity's token and forwards to QuotesApi.
 * The same origin is allowed by connect-src in public/staticwebapp.config.json.
 */
export const environment = {
  apiOrigin: 'https://quotes-gateway.wonderfulplant-3fd38584.centralindia.azurecontainerapps.io',
};
