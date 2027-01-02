// ARCHIVO GENERADO por web/scripts/gen-api.mjs desde src/Host/Erp.Api/openapi/Erp.Api.json.
// No editar a mano: ejecutar "npm run gen:api".
export interface paths {
    "/api/v1/me": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCurrentIdentity"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/permissions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetAccessCatalog"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/usage": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetOwnUsage"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/definitions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListRuleDefinitions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/uoms": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListUnits"];
        put?: never;
        post: operations["CreateUnit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/uoms/{unitId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateUnit"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/categories": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListProductCategories"];
        put?: never;
        post: operations["CreateProductCategory"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/categories/{categoryId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateProductCategory"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/tax-categories": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListProductTaxCategories"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/price-lists": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPriceLists"];
        put?: never;
        post: operations["CreatePriceList"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/price-lists/{priceListId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdatePriceList"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/prices": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPrices"];
        put?: never;
        post: operations["RegisterPrice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/prices/resolve": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ResolvePrice"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/prices/{priceId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["EndPrice"];
        post?: never;
        delete: operations["VoidPrice"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListProducts"];
        put?: never;
        post: operations["CreateProduct"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/by-barcode": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["FindProductByBarcode"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetProduct"];
        put: operations["UpdateProduct"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/uoms/{unit}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveProductUnit"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/barcodes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AddProductBarcode"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/barcodes/{barcodeId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["RemoveProductBarcode"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/variants": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateProductVariant"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/variants/{variantId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateProductVariant"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/catalog/products/{productId}/components/{componentId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveKitComponent"];
        post?: never;
        delete: operations["RemoveKitComponent"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCurrencies"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/{code}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveCurrency"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rate-types": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListRateTypes"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rate-types/{code}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveRateType"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/conversion": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ConvertCurrency"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListExchangeRates"];
        put?: never;
        post: operations["RegisterExchangeRate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates/import": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ImportExchangeRates"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates/{rateId}/history": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetExchangeRateHistory"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates/{rateId}/documents": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListExchangeRateDocuments"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates/{rateId}/correction": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CorrectExchangeRate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/currencies/rates/{rateId}/annulment": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AnnulExchangeRate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListUsers"];
        put?: never;
        post: operations["InviteUser"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetUser"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/block": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["BlockUser"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/activate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ActivateUser"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/invitation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ResendUserInvitation"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/sessions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListUserSessions"];
        put?: never;
        post?: never;
        delete: operations["RevokeUserSessions"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/sessions/{sessionId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["RevokeUserSession"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/security-policy": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetSecurityPolicy"];
        put: operations["UpdateSecurityPolicy"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/profile": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateMyProfile"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/sessions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListMySessions"];
        put?: never;
        post?: never;
        delete: operations["RevokeMyOtherSessions"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/sessions/{sessionId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["RevokeMySession"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/roles": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListRoles"];
        put?: never;
        post: operations["CreateRole"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/roles/predefined": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPredefinedRoles"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/roles/{roleId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetRole"];
        put: operations["UpdateRole"];
        post?: never;
        delete: operations["DeleteRole"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/roles": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListUserRoles"];
        put?: never;
        post: operations["AssignUserRole"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/users/{userId}/roles/{assignmentId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["UnassignUserRole"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/segregation-rules": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListSegregationRules"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/identity/segregation-rules/{resourceType}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateSegregationRule"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/stock": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListStock"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/availability": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetStockAvailability"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/kardex": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetKardex"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/costs": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListProductCosts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/alerts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListInventoryAlerts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/alerts/{alertId}/acknowledge": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AcknowledgeInventoryAlert"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/adjustments": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListAdjustments"];
        put?: never;
        post: operations["CreateAdjustment"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/adjustments/{adjustmentId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetAdjustment"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/adjustments/{adjustmentId}/approve": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApproveAdjustment"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/adjustments/{adjustmentId}/reject": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RejectAdjustment"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCounts"];
        put?: never;
        post: operations["CreateCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCount"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}/captures": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CaptureCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}/reconcile": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReconcileCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}/reopen": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReopenCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}/cancel": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CancelCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/counts/{countId}/adjust": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AdjustCount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/transfers": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListTransfers"];
        put?: never;
        post: operations["DispatchTransfer"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/transfers/{transferId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetTransfer"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/transfers/{transferId}/receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReceiveTransfer"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/transfers/{transferId}/close": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CloseTransfer"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/periods": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListInventoryPeriods"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/periods/close": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CloseInventoryPeriod"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/periods/reopen": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReopenInventoryPeriod"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/stock-levels": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListStockLevels"];
        put: operations["SaveStockLevel"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/inventory/stock-levels/{stockLevelId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["DeleteStockLevel"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/companies/{companyId}/connections": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListFiscalConnections"];
        put?: never;
        post: operations["CreateFiscalConnection"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/companies/{companyId}/connections/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateFiscalConnection"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/companies/{companyId}/connections/{id}/test": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["TestFiscalConnection"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/companies/{companyId}/connections/{id}/activate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ActivateFiscalConnection"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/companies/{companyId}/connections/{id}/close": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CloseFiscalConnection"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListFiscalDocuments"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/providers": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListFiscalDocumentProviders"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetFiscalDocument"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}/content": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["DownloadFiscalDocumentContent"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}/receipt": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["DownloadFiscalDocumentReceipt"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}/pdf": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["DownloadFiscalDocumentPdf"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}/resend": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ResendFiscalDocument"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/fiscal/documents/{id}/deliver": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["DeliverFiscalDocument"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/companies/{companyId}/fiscal-calendar": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetFiscalCalendar"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/companies/{companyId}/legal-reports": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListLegalReports"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/localization/companies/{companyId}/legal-reports/{code}/file": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["DownloadLegalReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/context": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetOrganizationContext"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/options": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetOrganizationOptions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/companies": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCompanies"];
        put?: never;
        post: operations["CreateCompany"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/companies/{companyId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateCompany"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/branches": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListBranches"];
        put?: never;
        post: operations["CreateBranch"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/branches/{branchId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateBranch"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/warehouses": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListWarehouses"];
        put?: never;
        post: operations["CreateWarehouse"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/warehouses/{warehouseId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateWarehouse"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/warehouses/{warehouseId}/locations": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListLocations"];
        put?: never;
        post: operations["CreateLocation"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/locations/{locationId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateLocation"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/numbering-series": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListNumberingSeries"];
        put?: never;
        post: operations["CreateNumberingSeries"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/numbering-series/alerts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListNumberingAlerts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/organization/numbering-series/{seriesId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateNumberingSeries"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/options": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPartyOptions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListParties"];
        put?: never;
        post: operations["CreateParty"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetParty"];
        put: operations["UpdateParty"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/roles/{role}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SavePartyRole"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/contacts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePartyContact"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/contacts/{contactId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdatePartyContact"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/addresses": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePartyAddress"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/addresses/{addressId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdatePartyAddress"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/tax-attributes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPartyTaxAttributes"];
        put?: never;
        post: operations["RegisterPartyTaxAttribute"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/parties/{partyId}/tax-attributes/{attributeId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["EndPartyTaxAttribute"];
        post?: never;
        delete: operations["VoidPartyTaxAttribute"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/test-tenants": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateTestTenant"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/plans": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPlanCatalog"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListTenants"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetTenant"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/usage": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetTenantUsage"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/plan": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["ChangeTenantPlan"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/add-ons": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AddTenantAddOn"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/add-ons/{itemId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["EndTenantAddOn"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/exceptions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AddEntitlementException"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/exceptions/{itemId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["EndEntitlementException"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/flags": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListTenantFlags"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/tenants/{tenantId}/flags/{flag}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SetTenantFlag"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/flags": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListFeatureFlags"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/flags/{flag}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SetFeatureFlagRollout"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/parameters": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListParameters"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/parameters/{key}/history": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetParameterHistory"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/parameters/{key}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SetParameter"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/menu": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetMyMenu"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/menu/shortcuts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetMyMenuShortcuts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/menu/favorites/{code}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["AddMyMenuFavorite"];
        post?: never;
        delete: operations["RemoveMyMenuFavorite"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/me/menu/recents/{code}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["RecordMyMenuItemOpened"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/platform/menu": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetMenuSettings"];
        put: operations["SaveMenuSettings"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/products/lookup": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["LookupPurchaseProducts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/pending-receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPendingReceipts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/from-requisition": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseOrderFromRequisition"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/close": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ClosePurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/cancel": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CancelPurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestPurchaseOrderApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/receivable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseOrderReceivable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/scan": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ScanPurchaseOrderLine"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts/from-order": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseReceipt"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts/{id}/invoiceable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseReceiptInvoiceable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts/{id}/returnable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseReceiptReturnable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/invoices/from-receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseInvoiceFromReceipts"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/support-documents/from-receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseSupportDocumentFromReceipts"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/returns/from-receipt": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseReturn"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/credit-notes/from-invoice": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreatePurchaseCreditNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/requisitions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseRequisitions"];
        put?: never;
        post: operations["CreatePurchaseRequisition"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/requisitions/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseRequisition"];
        put: operations["ReplacePurchaseRequisition"];
        post?: never;
        delete: operations["DeletePurchaseRequisition"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/requisitions/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseRequisition"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseOrders"];
        put?: never;
        post: operations["CreatePurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseOrder"];
        put: operations["ReplacePurchaseOrder"];
        post?: never;
        delete: operations["DeletePurchaseOrder"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/orders/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseReceipts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseReceipt"];
        put?: never;
        post?: never;
        delete: operations["DeletePurchaseReceipt"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/receipts/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseReceipt"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/invoices": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseInvoices"];
        put?: never;
        post: operations["CreatePurchaseInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/invoices/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseInvoice"];
        put: operations["ReplacePurchaseInvoice"];
        post?: never;
        delete: operations["DeletePurchaseInvoice"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/invoices/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/support-documents": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseSupportDocuments"];
        put?: never;
        post: operations["CreatePurchaseSupportDocument"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/support-documents/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseSupportDocument"];
        put: operations["ReplacePurchaseSupportDocument"];
        post?: never;
        delete: operations["DeletePurchaseSupportDocument"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/support-documents/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseSupportDocument"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/returns": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseReturns"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/returns/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseReturn"];
        put?: never;
        post?: never;
        delete: operations["DeletePurchaseReturn"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/returns/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseReturn"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/credit-notes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseCreditNotes"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/credit-notes/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPurchaseCreditNote"];
        put?: never;
        post?: never;
        delete: operations["DeletePurchaseCreditNote"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/credit-notes/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePurchaseCreditNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPurchaseApprovals"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/approvals/{id}/approve": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApprovePurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/approvals/{id}/reject": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RejectPurchaseOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates/options": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetWithholdingCertificateOptions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates/pending": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPendingWithholdingCertificates"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListWithholdingCertificates"];
        put?: never;
        post: operations["IssueWithholdingCertificate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetWithholdingCertificate"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates/{id}/pdf": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["DownloadWithholdingCertificatePdf"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/purchasing/withholding-certificates/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidWithholdingCertificate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/items": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListReceivableItems"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/items/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivableItem"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/parties/{partyId}/balances": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivablePartyBalances"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/aging": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivableAging"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/items/{id}/apply": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApplyReceivableCredit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receivable/allocations/{id}/reverse": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReverseReceivableAllocation"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/items": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPayableItems"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/items/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPayableItem"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/parties/{partyId}/balances": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPayablePartyBalances"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/aging": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPayableAging"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/items/{id}/apply": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApplyPayableCredit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/payable/allocations/{id}/reverse": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReversePayableAllocation"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receipts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListReceipts"];
        put?: never;
        post: operations["CreateReceipt"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receipts/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceipt"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/disbursements": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListDisbursements"];
        put?: never;
        post: operations["CreateDisbursement"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/disbursements/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetDisbursement"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/receipts/conversion": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ConvertReceiptAmount"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/revaluations": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RunRevaluation"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/revaluations/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetRevaluation"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/accounting/export": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ExportAccountingMovements"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/accounting/layouts": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListAccountingExportLayouts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/accounting/layouts/{code}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveAccountingExportLayout"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/withholdings/options": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivedWithholdingOptions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/withholdings": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListReceivedWithholdings"];
        put?: never;
        post: operations["RegisterReceivedWithholding"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/withholdings/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivedWithholding"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/withholdings/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidReceivedWithholding"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-registers": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCashRegisters"];
        put?: never;
        post: operations["CreateCashRegister"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-registers/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateCashRegister"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCashSessions"];
        put?: never;
        post: operations["OpenCashSession"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCashSession"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions/current": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCurrentCashSession"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions/{id}/movements": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateCashMovement"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions/{id}/close": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CloseCashSession"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/receivables/cash-sessions/{id}/review": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ReviewCashSession"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/dashboard": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetDashboard"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/sales": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetSalesReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/commissions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCommissionsReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/commission-movements": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCommissionMovementsReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/receivables-aging": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReceivablesAgingReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/payables-aging": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPayablesAgingReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/stock-valuation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetStockValuationReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/stock-movements": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetStockMovementsReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/turnover": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetStockTurnoverReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/replenishment": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReplenishmentReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/reports/fiscal-documents": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetFiscalDocumentsReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/sets": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListRuleSets"];
        put?: never;
        post: operations["CreateRuleSet"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/sets/{code}/versions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListRuleSetVersions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/sets/{code}/draft": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateRuleSetDraft"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/versions/{versionId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetRuleSetVersion"];
        put: operations["RenameRuleSet"];
        post?: never;
        delete: operations["DiscardRuleSetDraft"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/versions/{versionId}/rules": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["AddRule"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/versions/{versionId}/rules/{ruleId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["UpdateRule"];
        post?: never;
        delete: operations["RemoveRule"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/versions/{versionId}/simulation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["SimulateRuleSet"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/versions/{versionId}/publication": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["PublishRuleSet"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/value-units": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListValueUnits"];
        put?: never;
        post: operations["CreateValueUnit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/rules/value-units/{unitId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["ChangeValueUnit"];
        post?: never;
        delete: operations["RemoveValueUnit"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/quotes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListQuotes"];
        put?: never;
        post: operations["CreateQuote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/quotes/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetQuote"];
        put: operations["ReplaceQuote"];
        post?: never;
        delete: operations["DeleteQuote"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/quotes/calculate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CalculateQuote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/quotes/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueQuote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/quotes/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestQuoteApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListOrders"];
        put?: never;
        post: operations["CreateOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetOrder"];
        put: operations["ReplaceOrder"];
        post?: never;
        delete: operations["DeleteOrder"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/calculate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CalculateOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestOrderApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListInvoices"];
        put?: never;
        post: operations["CreateInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetInvoice"];
        put: operations["ReplaceInvoice"];
        post?: never;
        delete: operations["DeleteInvoice"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/calculate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CalculateInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestInvoiceApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListPosTickets"];
        put?: never;
        post: operations["CreatePosTicket"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPosTicket"];
        put: operations["ReplacePosTicket"];
        post?: never;
        delete: operations["DeletePosTicket"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/calculate": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CalculatePosTicket"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssuePosTicket"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestPosTicketApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCreditNotes"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCreditNote"];
        put?: never;
        post?: never;
        delete: operations["DeleteCreditNote"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueCreditNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestCreditNoteApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListDebitNotes"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetDebitNote"];
        put?: never;
        post?: never;
        delete: operations["DeleteDebitNote"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueDebitNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestDebitNoteApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/returns": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListReturns"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/returns/{id}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetReturn"];
        put?: never;
        post?: never;
        delete: operations["DeleteReturn"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/returns/{id}/issue": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["IssueReturn"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/returns/{id}/approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RequestReturnApproval"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidInvoice"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidPosTicket"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidCreditNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes/{id}/void": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["VoidDebitNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/from-invoice": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateCreditNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/debit-notes/from-invoice": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateDebitNote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/returns/from-credit-note": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateReturn"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/{id}/returnable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetInvoiceReturnable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/pos-tickets/{id}/returnable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetPosTicketReturnable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-notes/{id}/receivable": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetCreditNoteReceivable"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/from-quote": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateOrderFromQuote"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/{id}/cancel": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CancelOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/orders/{id}/pending": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetOrderPending"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/invoices/from-order": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CreateInvoiceFromOrder"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/products/lookup": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["LookupSalesProducts"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/companies/{companyId}/commission-rates": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCommissionRates"];
        put?: never;
        post: operations["RegisterCommissionRate"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/companies/{companyId}/commission-rates/{rateId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["EndCommissionRate"];
        post?: never;
        delete: operations["VoidCommissionRate"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/discount-approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListDiscountApprovals"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/discount-approvals/{id}/approve": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApproveDiscount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/discount-approvals/{id}/reject": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RejectDiscount"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-approvals": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListCreditApprovals"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-approvals/{id}/approve": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ApproveCredit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/sales/credit-approvals/{id}/reject": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["RejectCredit"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/definitions": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListImportDefinitions"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/definitions/{definition}/template": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetImportTemplate"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/definitions/{definition}/mappings": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListImportMappings"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/definitions/{definition}/files": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["UploadImportFile"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/mappings": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put: operations["SaveImportMapping"];
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/mappings/{mappingId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post?: never;
        delete: operations["DeleteImportMapping"];
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListImports"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetImport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}/validation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ValidateImport"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}/confirmation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["ConfirmImport"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}/cancellation": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get?: never;
        put?: never;
        post: operations["CancelImport"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}/errors": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListImportErrors"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/imports/{jobId}/errors/file": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetImportErrorReport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/exports/lists": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListExportLists"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/exports": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["ListExports"];
        put?: never;
        post: operations["CreateExport"];
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/exports/{exportId}": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetExport"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
    "/api/v1/exports/{exportId}/file": {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        get: operations["GetExportFile"];
        put?: never;
        post?: never;
        delete?: never;
        options?: never;
        head?: never;
        patch?: never;
        trace?: never;
    };
}
export type webhooks = Record<string, never>;
export interface components {
    schemas: {
        AccessCatalogResponse: {
            permissions: components["schemas"]["PermissionResponse"][];
            limits: components["schemas"]["LimitDefinitionResponse"][];
        };
        AddBarcodeRequest: {
            code: null | string;
            unit: null | string;
        };
        AddEntitlementExceptionRequest: {
            module: null | string;
            feature: null | string;
            reason: null | string;
            /** Format: date-time */
            validFrom: null | string;
            /** Format: date-time */
            validTo: null | string;
        };
        AddOnResponse: {
            code: string;
            nameKey: string;
            moduleCode: null | string;
        };
        AddTenantAddOnRequest: {
            addOn: null | string;
            /** Format: int32 */
            quantity: null | number | string;
            /** Format: date-time */
            validFrom: null | string;
            /** Format: date-time */
            validTo: null | string;
        };
        AdjustmentLineRequest: {
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            locationId: null | string;
            lotNumber: null | string;
            /** Format: date */
            expiresOn: null | string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: double */
            unitCost: null | number | string;
        };
        AdjustmentLineResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            lineNo: number | string;
            /** Format: uuid */
            productId: string;
            sku: null | string;
            productName: null | string;
            /** Format: uuid */
            locationId: null | string;
            locationCode: null | string;
            lotNumber: null | string;
            /** Format: date */
            expiresOn: null | string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: double */
            unitCost: null | number | string;
            /** Format: double */
            value: null | number | string;
        };
        AdjustmentResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            warehouseId: string;
            reason: string;
            notes: null | string;
            status: string;
            /** Format: date */
            postingDate: string;
            sourceType: null | string;
            /** Format: uuid */
            sourceId: null | string;
            /** Format: uuid */
            requestedBy: string;
            /** Format: uuid */
            reviewedBy: null | string;
            /** Format: date-time */
            reviewedAt: null | string;
            rejectionReason: null | string;
            /** Format: double */
            postedValue: null | number | string;
            lines: components["schemas"]["AdjustmentLineResponse"][];
            /** Format: uint32 */
            rowVersion: number | string;
        };
        AgingReportRow: {
            /** Format: uuid */
            partyId: string;
            identification: null | string;
            name: null | string;
            /** Format: double */
            current: number | string;
            /** Format: double */
            days1To30: number | string;
            /** Format: double */
            days31To60: number | string;
            /** Format: double */
            days61To90: number | string;
            /** Format: double */
            over90: number | string;
            /** Format: double */
            credits: number | string;
            /** Format: double */
            balance: number | string;
        };
        AgingReportTotals: {
            /** Format: int32 */
            parties: number | string;
            /** Format: double */
            current: number | string;
            /** Format: double */
            days1To30: number | string;
            /** Format: double */
            days31To60: number | string;
            /** Format: double */
            days61To90: number | string;
            /** Format: double */
            over90: number | string;
            /** Format: double */
            credits: number | string;
            /** Format: double */
            balance: number | string;
        };
        AgingResponse: {
            /** Format: uuid */
            partyId: string;
            currency: string;
            /** Format: double */
            current: number | string;
            /** Format: double */
            days1To30: number | string;
            /** Format: double */
            days31To60: number | string;
            /** Format: double */
            days61To90: number | string;
            /** Format: double */
            over90: number | string;
            /** Format: double */
            credits: number | string;
            /** Format: double */
            total: number | string;
            partyName: null | string;
        };
        AllocationResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            chargeItemId: string;
            /** Format: uuid */
            creditItemId: string;
            otherNumber: null | string;
            otherSourceType: string;
            /** Format: uuid */
            paymentId: null | string;
            /** Format: date */
            appliedOn: string;
            /** Format: double */
            chargeAmount: number | string;
            /** Format: double */
            creditAmount: number | string;
            /** Format: double */
            chargeBase: number | string;
            /** Format: double */
            creditBase: number | string;
            /** Format: double */
            fxDifference: number | string;
            automatic: boolean;
            /** Format: date */
            reversedOn: null | string;
            reversalReason: null | string;
        };
        AnnulRateRequest: {
            reason: null | string;
        };
        ApplicationRequest: {
            /** Format: uuid */
            itemId: string;
            /** Format: double */
            amount: null | number | string;
            /** Format: double */
            creditAmount: null | number | string;
        };
        AppliedRateResponse: {
            /** Format: uuid */
            id: string;
            from: string;
            to: string;
            /** Format: date */
            valueDate: string;
            /** Format: time */
            valueTime: string;
            /** Format: double */
            rate: number | string;
            inverted: boolean;
            isStale: boolean;
            /** Format: int32 */
            ageInDays: number | string;
        };
        ApplyRequest: {
            applications: components["schemas"]["ApplicationRequest"][];
            /** Format: date */
            date: null | string;
        };
        ApprovalContext: {
            documentType: string;
            documentNumber: null | string;
            /** Format: double */
            documentTotal: number | string;
            documentCurrency: string;
            partyName: null | string;
            requestedByName: null | string;
        };
        ApprovalResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            documentId: string;
            kind: string;
            /** Format: double */
            requestedValue: number | string;
            currency: null | string;
            status: string;
            /** Format: uuid */
            requestedBy: string;
            /** Format: date-time */
            requestedAt: string;
            /** Format: uuid */
            decidedBy: null | string;
            /** Format: date-time */
            decidedAt: null | string;
            note: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
            context?: null | components["schemas"]["ApprovalContext"];
        };
        AssignRoleRequest: {
            /** Format: uuid */
            roleId: null | string;
            scopeKind: null | string;
            /** Format: uuid */
            scopeId: null | string;
        };
        BalanceIndicator: {
            /** Format: double */
            pending: number | string;
            /** Format: double */
            overdue: number | string;
        };
        BalanceResponse: {
            currency: string;
            /** Format: double */
            charges: number | string;
            /** Format: double */
            credits: number | string;
            /** Format: double */
            net: number | string;
            /** Format: double */
            carriedBase: number | string;
        };
        BarcodeMatchResponse: {
            /** Format: uuid */
            productId: string;
            unit: string;
        };
        BarcodeResponse: {
            /** Format: uuid */
            id: string;
            code: string;
            unit: string;
        };
        BranchResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            code: string;
            name: string;
            address: null | string;
            municipalityCode: null | string;
            timeZone: string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CancelOrderRequest: {
            reason: string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        CaptureCountRequest: {
            barcode: null | string;
            /** Format: uuid */
            productId: null | string;
            /** Format: uuid */
            locationId: null | string;
            lotNumber: null | string;
            /** Format: double */
            quantity: number | string;
            unit: null | string;
            /** @default false */
            replace?: boolean;
        };
        CashAmountRequest: {
            currency: null | string;
            /** Format: double */
            amount: number | string;
        };
        CashCollectedResponse: {
            method: string;
            currency: string;
            /** Format: double */
            amount: number | string;
            /** Format: int32 */
            receipts: number | string;
        };
        CashCountResponse: {
            currency: string;
            /** Format: double */
            expected: number | string;
            /** Format: double */
            counted: number | string;
            /** Format: double */
            difference: number | string;
            /** Format: double */
            differenceBase: number | string;
        };
        CashMovementRequest: {
            kind: string;
            concept: string;
            currency: null | string;
            /** Format: double */
            amount: number | string;
            note: string;
        };
        CashMovementResponse: {
            /** Format: uuid */
            id: string;
            kind: string;
            concept: string;
            currency: string;
            /** Format: double */
            amount: number | string;
            note: null | string;
        };
        CashRegisterResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            code: string;
            name: string;
            isActive: boolean;
            inUse: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CashSessionResponse: {
            session: components["schemas"]["CashSessionSummaryResponse"];
            movements: components["schemas"]["CashMovementResponse"][];
            counts: components["schemas"]["CashCountResponse"][];
            collected: components["schemas"]["CashCollectedResponse"][];
            closingNote: null | string;
            /** Format: uuid */
            reviewedBy: null | string;
            reviewerName: null | string;
            /** Format: date-time */
            reviewedAt: null | string;
            reviewNote: null | string;
        };
        CashSessionSummaryResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            registerId: string;
            registerCode: string;
            registerName: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            cashierId: string;
            cashierName: null | string;
            /** Format: date */
            openedOn: string;
            /** Format: date-time */
            openedAt: string;
            /** Format: date-time */
            closedAt: null | string;
            status: string;
        };
        CatalogPriceListResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            currency: string;
            pricesIncludeTax: boolean;
            isDefault: boolean;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CategoriesResponse: {
            items: components["schemas"]["CategoryResponse"][];
        };
        CategoryResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CertificateLineResponse: {
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: uuid */
            documentId: string;
            documentType: string;
            documentNumber: null | string;
            controlNumber: null | string;
            /** Format: date */
            documentDate: string;
            /** Format: double */
            documentTotal: number | string;
            /** Format: double */
            taxBase: number | string;
            /** Format: double */
            rate: number | string;
            /** Format: double */
            withheld: number | string;
        };
        CertificateResponse: {
            header: components["schemas"]["CertificateSummary"];
            notes: null | string;
            statusReason: null | string;
            /** Format: date-time */
            voidedAt: null | string;
            lines: components["schemas"]["CertificateLineResponse"][];
        };
        CertificateSummary: {
            /** Format: uuid */
            id: string;
            status: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: string;
            supplierName: null | string;
            number: null | string;
            /** Format: date */
            date: string;
            taxCode: string;
            currency: string;
            /** Format: double */
            total: number | string;
            hasPdf: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        ChangePlanRequest: {
            plan: null | string;
        };
        ChangeValueUnitRequest: {
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            /** Format: double */
            value: null | number | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
            rateCurrency?: null | string;
            rateType?: null | string;
        };
        CloseCashSessionRequest: {
            counts: components["schemas"]["CashAmountRequest"][];
            note: null | string;
        };
        ClosePeriodRequest: {
            /** Format: uuid */
            companyId: string;
            /** Format: date */
            month: string;
        };
        CloseTransferRequest: {
            notes: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        CommissionMovementReportRow: {
            /** Format: uuid */
            id: string;
            day: string;
            /** Format: uuid */
            salespersonId: string;
            salespersonName: null | string;
            /** Format: uuid */
            documentId: string;
            documentType: string;
            number: null | string;
            customerName: null | string;
            isReversal: boolean;
            /** Format: double */
            sales: number | string;
            /** Format: double */
            percent: number | string;
            /** Format: double */
            amount: number | string;
        };
        CommissionMovementReportTotals: {
            /** Format: int64 */
            movements: number | string;
            /** Format: double */
            sales: number | string;
            /** Format: double */
            amount: number | string;
        };
        CommissionRateResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            salespersonId: null | string;
            salespersonName: null | string;
            /** Format: double */
            percent: number | string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            isVoided: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CommissionReportRow: {
            /** Format: uuid */
            salespersonId: string;
            identification: null | string;
            name: null | string;
            /** Format: double */
            sales: number | string;
            /** Format: double */
            earned: number | string;
            /** Format: double */
            subtracted: number | string;
            /** Format: double */
            net: number | string;
        };
        CommissionReportTotals: {
            /** Format: int32 */
            salespeople: number | string;
            /** Format: double */
            sales: number | string;
            /** Format: double */
            earned: number | string;
            /** Format: double */
            subtracted: number | string;
            /** Format: double */
            net: number | string;
        };
        CompanyAttributeResponse: {
            code: string;
            name: string;
            required: boolean;
            multiple: boolean;
            options: components["schemas"]["NamedCodeResponse"][];
        };
        CompanyFiscalConnectionsResponse: {
            providers: components["schemas"]["FiscalProviderResponse"][];
            connections: components["schemas"]["FiscalConnectionResponse"][];
        };
        CompanyResponse: {
            /** Format: uuid */
            id: string;
            legalName: string;
            countryCode: string;
            baseCurrency: string;
            taxIdType: null | string;
            taxId: null | string;
            taxIdCheckDigit: null | string;
            localizationPackage: null | string;
            localizationVersion: null | string;
            ext: components["schemas"]["JsonElement"];
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CompanyWithholdingCertificates: {
            /** Format: uuid */
            companyId: string;
            taxes: components["schemas"]["WithholdingCertificateOption"][];
        };
        ConditionTraceResponse: {
            path: string;
            operator: string;
            attribute: null | string;
            passed: boolean;
            children: components["schemas"]["ConditionTraceResponse"][];
        };
        ConfirmImportRequest: {
            skipInvalid: boolean;
        };
        ContextBranchResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            code: string;
            name: string;
            timeZone: string;
            isActive: boolean;
        };
        ContextCompanyResponse: {
            /** Format: uuid */
            id: string;
            legalName: string;
            baseCurrency: string;
            isActive: boolean;
            /** @default false */
            usesCertificates?: boolean;
        };
        ContextWarehouseResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            branchId: string;
            code: string;
            name: string;
            type: string;
            isActive: boolean;
        };
        ConversionResponse: {
            /** Format: double */
            exactAmount: number | string;
            /** Format: double */
            amount: number | string;
            currency: string;
            rate: null | components["schemas"]["AppliedRateResponse"];
        };
        ConvertQuoteRequest: {
            /** Format: uuid */
            quoteId: string;
            /** @default false */
            issue?: boolean;
        };
        ConvertRequest: {
            /** Format: double */
            amount: null | number | string;
            from: null | string;
            to: null | string;
            /** Format: date */
            date: null | string;
            /** Format: time */
            time: null | string;
            rateType: null | string;
        };
        CorrectRateRequest: {
            /** Format: double */
            rate: null | number | string;
            reason: null | string;
        };
        CorrectionResponse: {
            /** Format: uuid */
            invoiceId: string;
            reason: string;
            invoiceNumber?: null | string;
        };
        CountCaptureResponse: {
            /** Format: uuid */
            lineId: string;
            /** Format: uuid */
            productId: string;
            sku: string;
            productName: string;
            unit: string;
            /** Format: uuid */
            locationId: null | string;
            /** Format: double */
            counted: number | string;
        };
        CountLineResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            productId: string;
            sku: string;
            productName: string;
            unit: string;
            /** Format: uuid */
            locationId: null | string;
            locationCode: null | string;
            lotNumber: null | string;
            /** Format: double */
            theoretical: number | string;
            /** Format: double */
            counted: null | number | string;
            /** Format: double */
            difference: null | number | string;
        };
        CountResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            warehouseId: string;
            /** Format: uuid */
            locationId: null | string;
            /** Format: uuid */
            categoryId: null | string;
            status: string;
            /** Format: date */
            countDate: string;
            /** Format: date-time */
            frozenAt: string;
            notes: null | string;
            /** Format: uuid */
            adjustmentId: null | string;
            /** Format: int32 */
            lineCount: number | string;
            /** Format: int32 */
            countedLines: number | string;
            lines: components["schemas"]["CountLineResponse"][];
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CreateAdjustmentRequest: {
            /** Format: uuid */
            warehouseId: string;
            reason: string;
            notes: null | string;
            /** Format: date */
            postingDate: null | string;
            lines: components["schemas"]["AdjustmentLineRequest"][];
        };
        CreateBranchRequest: {
            /** Format: uuid */
            companyId: null | string;
            code: null | string;
            name: null | string;
            address: null | string;
            municipalityCode: null | string;
            timeZone: null | string;
            isActive: null | boolean;
        };
        CreateCashRegisterRequest: {
            /** Format: uuid */
            branchId: string;
            code: string;
            name: string;
            isActive: boolean;
        };
        CreateCountRequest: {
            /** Format: uuid */
            warehouseId: string;
            /** Format: uuid */
            locationId: null | string;
            /** Format: uuid */
            categoryId: null | string;
            /** Format: date */
            countDate: null | string;
            notes: null | string;
        };
        CreateExportRequest: {
            list: string;
            format: string;
            parameters: null | {
                [key: string]: string;
            };
        };
        CreateFiscalConnectionRequest: {
            provider: null | string;
            environment: null | string;
            contract: null | string;
            settings: null | {
                [key: string]: string;
            };
            secrets: null | {
                [key: string]: string;
            };
        };
        CreateLocationRequest: {
            /** Format: uuid */
            parentId: null | string;
            code: null | string;
            name: null | string;
            isActive: null | boolean;
        };
        CreatePartyRequest: {
            /** Format: uuid */
            companyId: null | string;
            kind: null | string;
            idType: null | string;
            idNumber: null | string;
            idCheckDigit: null | string;
            firstName: null | string;
            middleName: null | string;
            lastName: null | string;
            secondLastName: null | string;
            legalName: null | string;
            tradeName: null | string;
            isActive: null | boolean;
        };
        CreatePriceListRequest: {
            name: null | string;
            currency: null | string;
            pricesIncludeTax: null | boolean;
            isDefault: null | boolean;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
        };
        CreateProductRequest: {
            type: null | string;
            baseUnit: null | string;
            sku: null | string;
            name: null | string;
            /** Format: uuid */
            categoryId: null | string;
            tracksLots: null | boolean;
            tracksSerials: null | boolean;
            tracksExpiry: null | boolean;
            isWeighable: null | boolean;
            costingMethod: null | string;
            taxCategory: null | string;
            withholdingCategory: null | string;
        };
        CreateRoleRequest: {
            name: null | string;
            description: null | string;
            permissions: null | string[];
            limits: null | components["schemas"]["RoleLimitDto"][];
        };
        CreateRuleSetRequest: {
            code: null | string;
            name: null | string;
            definitionKey: null | string;
        };
        CreateTestTenantRequest: {
            name: null | string;
            /** Format: uuid */
            planId: null | string;
            shardKey: null | string;
            region: null | string;
            admin: null | components["schemas"]["TenantAdminRequest"];
        };
        CreateUnitRequest: {
            code: null | string;
            name: null | string;
            category: null | string;
            /** Format: double */
            factor: null | number | string;
            /** Format: int32 */
            decimals: null | number | string;
        };
        CreateValueUnitRequest: {
            code: null | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            /** Format: double */
            value: null | number | string;
            rateCurrency?: null | string;
            rateType?: null | string;
        };
        CreateWarehouseRequest: {
            /** Format: uuid */
            branchId: null | string;
            code: null | string;
            name: null | string;
            type: null | string;
            allowsNegativeStock: null | boolean;
            isActive: null | boolean;
        };
        CreditNoteLineRequest: {
            /** Format: uuid */
            invoiceLineId: string;
            /** Format: double */
            quantity: number | string;
            disposition: string;
            /** Format: uuid */
            warehouseId?: null | string;
        };
        CreditNoteRequest: {
            /** Format: uuid */
            invoiceId: string;
            reason: string;
            lines: null | components["schemas"]["CreditNoteLineRequest"][];
            disposition?: null | string;
            /** @default false */
            issue?: boolean;
        };
        CurrencyListResponse: {
            items: components["schemas"]["CurrencyResponse"][];
            catalog: components["schemas"]["IsoCurrencyResponse"][];
        };
        CurrencyResponse: {
            code: string;
            /** Format: int32 */
            decimalPlaces: number | string;
            rounding: string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        CurrentIdentity: {
            /** Format: uuid */
            userId: string;
            /** Format: uuid */
            tenantId: string;
            username: null | string;
            email: string;
            displayName: string;
            language: string;
            timeZone: string;
            permissions: string[];
            modules: string[];
            features: string[];
            flags: string[];
        };
        CursorPageOfAdjustmentResponse: {
            items: components["schemas"]["AdjustmentResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfApprovalResponse: {
            items: components["schemas"]["ApprovalResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfBranchResponse: {
            items: components["schemas"]["BranchResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCashRegisterResponse: {
            items: components["schemas"]["CashRegisterResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCashSessionSummaryResponse: {
            items: components["schemas"]["CashSessionSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCertificateSummary: {
            items: components["schemas"]["CertificateSummary"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCommissionRateResponse: {
            items: components["schemas"]["CommissionRateResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCompanyResponse: {
            items: components["schemas"]["CompanyResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfCountResponse: {
            items: components["schemas"]["CountResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfExchangeRateResponse: {
            items: components["schemas"]["ExchangeRateResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfExportJobResponse: {
            items: components["schemas"]["ExportJobResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfFiscalDocumentResponse: {
            items: components["schemas"]["FiscalDocumentResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfImportJobResponse: {
            items: components["schemas"]["ImportJobResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfImportRowErrorResponse: {
            items: components["schemas"]["ImportRowErrorResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfInventoryAlertResponse: {
            items: components["schemas"]["InventoryAlertResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfLocationResponse: {
            items: components["schemas"]["LocationResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfNumberingSeriesResponse: {
            items: components["schemas"]["NumberingSeriesResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfOpenItemResponse: {
            items: components["schemas"]["OpenItemResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPartyListItemResponse: {
            items: components["schemas"]["PartyListItemResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPaymentSummaryResponse: {
            items: components["schemas"]["PaymentSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPendingCertificateResponse: {
            items: components["schemas"]["PendingCertificateResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPriceRowResponse: {
            items: components["schemas"]["PriceRowResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfProductListItemResponse: {
            items: components["schemas"]["ProductListItemResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPurchaseApprovalResponse: {
            items: components["schemas"]["PurchaseApprovalResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfPurchaseDocumentSummary: {
            items: components["schemas"]["PurchaseDocumentSummary"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfRateDocument: {
            items: components["schemas"]["RateDocument"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfRoleSummaryResponse: {
            items: components["schemas"]["RoleSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfRuleSetSummaryResponse: {
            items: components["schemas"]["RuleSetSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfRuleSetVersionSummaryResponse: {
            items: components["schemas"]["RuleSetVersionSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfSalesDocumentSummary: {
            items: components["schemas"]["SalesDocumentSummary"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfStockBalanceResponse: {
            items: components["schemas"]["StockBalanceResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfStockLevelResponse: {
            items: components["schemas"]["StockLevelResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfTenantSummaryResponse: {
            items: components["schemas"]["TenantSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfTransferResponse: {
            items: components["schemas"]["TransferResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfUserResponse: {
            items: components["schemas"]["UserResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfValueUnitResponse: {
            items: components["schemas"]["ValueUnitResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfWarehouseResponse: {
            items: components["schemas"]["WarehouseResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        CursorPageOfWithholdingSummaryResponse: {
            items: components["schemas"]["WithholdingSummaryResponse"][];
            nextCursor: null | string;
            hasMore?: boolean;
        };
        DashboardResponse: {
            currency: string;
            /** Format: date */
            today: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            salesToday: null | components["schemas"]["SalesIndicator"];
            salesMonth: null | components["schemas"]["SalesIndicator"];
            receivable: null | components["schemas"]["BalanceIndicator"];
            payable: null | components["schemas"]["BalanceIndicator"];
            stock: null | components["schemas"]["StockIndicator"];
            /** Format: int32 */
            belowMinimum: null | number | string;
        };
        DebitNoteLineRequest: {
            /** Format: uuid */
            invoiceLineId: null | string;
            description: null | string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            unitPrice: number | string;
            taxCategory?: null | string;
            withholdingCategory?: null | string;
        };
        DebitNoteRequest: {
            /** Format: uuid */
            invoiceId: string;
            reason: string;
            lines: components["schemas"]["DebitNoteLineRequest"][];
            /** @default false */
            issue?: boolean;
        };
        DecideApprovalRequest: {
            note: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        DecidePurchaseApprovalRequest: {
            note: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        DispatchTransferRequest: {
            /** Format: uuid */
            originWarehouseId: string;
            /** Format: uuid */
            destinationWarehouseId: string;
            /** Format: uuid */
            transitWarehouseId: null | string;
            /** Format: date */
            dispatchDate: null | string;
            notes: null | string;
            lines: components["schemas"]["TransferLineRequest"][];
        };
        EndCommissionRateRequest: {
            /** Format: date */
            validTo: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        EndPriceRequest: {
            /** Format: date */
            validTo: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        EndTaxAttributeRequest: {
            /** Format: date */
            validTo: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        EntitlementExceptionResponse: {
            /** Format: uuid */
            id: string;
            moduleCode: null | string;
            featureCode: null | string;
            reason: string;
            /** Format: date-time */
            validFrom: string;
            /** Format: date-time */
            validTo: null | string;
            status: string;
        };
        EvaluatedRuleResponse: {
            code: string;
            status: string;
            outcome: null | components["schemas"]["JsonElement"];
            condition: null | components["schemas"]["ConditionTraceResponse"];
        };
        EvaluationErrorResponse: {
            code: string;
            messageKey: string;
            args: null | Record<string, never>;
        };
        EvaluationResponse: {
            error: null | components["schemas"]["EvaluationErrorResponse"];
            rules: components["schemas"]["EvaluatedRuleResponse"][];
        };
        ExchangeRateHistoryResponse: {
            items: components["schemas"]["ExchangeRateResponse"][];
        };
        ExchangeRateResponse: {
            /** Format: uuid */
            id: string;
            from: string;
            to: string;
            rateType: string;
            /** Format: date */
            valueDate: string;
            /** Format: time */
            valueTime: string;
            /** Format: double */
            rate: number | string;
            source: string;
            providerCode: null | string;
            status: string;
            reason: null | string;
            /** Format: date-time */
            createdAt: string;
            createdBy: null | string;
        };
        ExportColumnRequest: {
            header: null | string;
            field: string;
            value: null | string;
        };
        ExportJobResponse: {
            /** Format: uuid */
            id: string;
            list: string;
            format: string;
            status: string;
            /** Format: int32 */
            processedRows: number | string;
            fileName: null | string;
            failure: null | string;
            /** Format: date-time */
            createdAt: string;
            /** Format: date-time */
            finishedAt: null | string;
        };
        ExportLayoutRequest: {
            name: string;
            delimiter: string;
            dateFormat: string;
            decimalSeparator: string;
            includeHeader: boolean;
            columns: components["schemas"]["ExportColumnRequest"][];
            accounts: null | {
                [key: string]: string;
            };
        };
        ExportLayoutResponse: {
            code: string;
            name: string;
            delimiter: string;
            dateFormat: string;
            decimalSeparator: string;
            includeHeader: boolean;
            columns: components["schemas"]["ExportColumnRequest"][];
            accounts: {
                [key: string]: string;
            };
        };
        ExportListResponse: {
            key: string;
            name: string;
            columns: string[];
            parameters: string[];
        };
        FeatureFlagListResponse: {
            flags: components["schemas"]["FeatureFlagResponse"][];
        };
        FeatureFlagResponse: {
            name: string;
            descriptionKey: string;
            /** Format: int32 */
            percentage: number | string;
        };
        FiscalCalendarResponse: {
            /** Format: date */
            today: string;
            items: components["schemas"]["FiscalDeadlineResponse"][];
        };
        FiscalConnectionResponse: {
            /** Format: uuid */
            id: string;
            provider: string;
            providerName: string;
            environment: string;
            contract: string;
            status: string;
            settings: {
                [key: string]: string;
            };
            hasSecrets: boolean;
            /** Format: date-time */
            testedAt: null | string;
            testErrorCode: null | string;
            testErrorText: null | string;
            /** Format: date-time */
            activatedAt: null | string;
            /** Format: date-time */
            closedAt: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        FiscalDeadlineResponse: {
            obligation: string;
            name: string;
            /** Format: date */
            periodStart: string;
            /** Format: date */
            periodEnd: string;
            /** Format: date */
            dueDate: string;
            /** Format: int32 */
            daysLeft: number | string;
            alert: boolean;
        };
        FiscalDeliveryResponse: {
            /** Format: uuid */
            id: string;
            status: string;
            recipient: null | string;
            /** Format: date-time */
            requestedAt: string;
            /** Format: date-time */
            sentAt: null | string;
            /** Format: date-time */
            nextAttemptAt: null | string;
            errorCode: null | string;
        };
        FiscalDocumentDetailResponse: {
            document: components["schemas"]["FiscalDocumentResponse"];
            rounds: components["schemas"]["FiscalRoundResponse"][];
            deliveries: components["schemas"]["FiscalDeliveryResponse"][];
            canDeliver: boolean;
            hasPdf: boolean;
        };
        FiscalDocumentResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            documentId: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: null | string;
            documentType: string;
            number: null | string;
            /** Format: date-time */
            issuedAt: string;
            status: string;
            inContingency: boolean;
            provider: null | string;
            providerName: null | string;
            environment: null | string;
            simulated: boolean;
            messages: string[];
            errorCode: null | string;
            errorText: null | string;
            canResend: boolean;
        };
        FiscalFieldOptionResponse: {
            value: string;
            name: string;
        };
        FiscalProviderFieldResponse: {
            key: string;
            name: string;
            required: boolean;
            secret: boolean;
            options: components["schemas"]["FiscalFieldOptionResponse"][];
        };
        FiscalProviderResponse: {
            code: string;
            name: string;
            environments: string[];
            contracts: string[];
            fields: components["schemas"]["FiscalProviderFieldResponse"][];
        };
        FiscalRoundResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            round: number | string;
            status: string;
            providerName: null | string;
            environment: null | string;
            /** Format: int32 */
            attempts: number | string;
            /** Format: date-time */
            nextAttemptAt: null | string;
            /** Format: date-time */
            failingSince: null | string;
            /** Format: date-time */
            settledAt: null | string;
            trackingId: null | string;
            uniqueCode: null | string;
            controlNumber: null | string;
            messages: string[];
            errorCode: null | string;
            errorText: null | string;
            hasContent: boolean;
            hasReceipt: boolean;
        };
        FiscalStatusCount: {
            documentType: string;
            status: string;
            /** Format: int64 */
            documents: number | string;
            /** Format: int64 */
            inContingency: number | string;
        };
        FiscalStatusReportResponse: {
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            items: components["schemas"]["FiscalStatusCount"][];
        };
        ImportDefinitionResponse: {
            key: string;
            name: string;
            allowPartial: boolean;
            keyFields: string[];
            fields: components["schemas"]["ImportFieldResponse"][];
            options: components["schemas"]["ImportFieldResponse"][];
        };
        ImportErrorResponse: {
            /** Format: int32 */
            line: number | string;
            code: string;
            message: string;
            args: null | Record<string, never>;
        };
        ImportFieldResponse: {
            name: string;
            title: string;
            help: string;
            kind: string;
            required: boolean;
            /** Format: int32 */
            maxLength: null | number | string;
            choices: string[];
            /** Format: int32 */
            scale: null | number | string;
            minimum: null | string;
            maximum: null | string;
        };
        ImportJobResponse: {
            /** Format: uuid */
            id: string;
            definition: string;
            status: string;
            fileName: string;
            format: string;
            headers: string[];
            mapping: null | {
                [key: string]: string;
            };
            options: null | {
                [key: string]: string;
            };
            decimalSeparator: string;
            skipInvalid: boolean;
            /** Format: int32 */
            totalRows: null | number | string;
            /** Format: int32 */
            processedRows: number | string;
            /** Format: int32 */
            errorRows: number | string;
            /** Format: int32 */
            errorCount: number | string;
            errorsTruncated: boolean;
            /** Format: int32 */
            appliedRows: number | string;
            /** Format: int32 */
            skippedRows: number | string;
            failure: null | string;
            /** Format: date-time */
            createdAt: string;
            /** Format: date-time */
            startedAt: null | string;
            /** Format: date-time */
            finishedAt: null | string;
        };
        ImportMappingResponse: {
            /** Format: uuid */
            id: string;
            definition: string;
            name: string;
            mapping: {
                [key: string]: string;
            };
        };
        ImportRatesRequest: {
            content: null | string;
            decimalSeparator: null | string;
            dryRun: null | boolean;
        };
        ImportRatesResponse: {
            saved: boolean;
            /** Format: int32 */
            created: number | string;
            /** Format: int32 */
            unchanged: number | string;
            errors: components["schemas"]["ImportErrorResponse"][];
        };
        ImportRowErrorResponse: {
            /** Format: int32 */
            row: number | string;
            field: null | string;
            column: null | string;
            code: string;
            message: string;
            value: null | string;
            args: null | components["schemas"]["JsonElement"];
            phase: string;
        };
        IncludedLimits: {
            /** Format: int32 */
            companies: null | number | string;
            /** Format: int32 */
            branches: null | number | string;
            /** Format: int64 */
            fiscalDocuments: null | number | string;
            /** Format: int64 */
            users: null | number | string;
            /** Format: int64 */
            storageBytes: null | number | string;
        };
        InstallmentResponse: {
            /** Format: int32 */
            number: number | string;
            /** Format: date */
            dueDate: string;
            /** Format: double */
            amount: number | string;
        };
        InventoryAlertResponse: {
            /** Format: uuid */
            id: string;
            kind: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            warehouseId: null | string;
            /** Format: date */
            alertDate: string;
            /** Format: int32 */
            affectedMovements: number | string;
            /** Format: double */
            amount: number | string;
            /** Format: date-time */
            acknowledgedAt: null | string;
        };
        InviteUserRequest: {
            email: null | string;
            firstName: null | string;
            lastName: null | string;
            language: null | string;
            timeZone: null | string;
            /** @default false */
            isAdministrator?: boolean;
        };
        InvoiceFromReceiptsRequest: {
            receiptIds: string[];
            supplierNumber: string;
            /** Format: date */
            supplierDate: null | string;
            lines: null | components["schemas"]["PurchaseInvoiceLineRequest"][];
            /** Format: date */
            documentDate?: null | string;
            /** @default false */
            issue?: boolean;
            controlNumber?: null | string;
        };
        InvoiceMatchResponse: {
            /** Format: uuid */
            receiptLineId: string;
            /** Format: uuid */
            orderLineId: null | string;
            /** Format: double */
            expectedUnitPrice: number | string;
            /** Format: double */
            invoicedUnitPrice: number | string;
            /** Format: double */
            receivedQuantity: number | string;
            /** Format: double */
            invoicedQuantity: number | string;
            /** Format: double */
            priceVariancePercent: number | string;
            /** Format: double */
            quantityVariancePercent: number | string;
        };
        InvoiceOrderLineRequest: {
            /** Format: uuid */
            orderLineId: string;
            /** Format: double */
            quantity: number | string;
        };
        InvoiceOrderRequest: {
            /** Format: uuid */
            orderId: string;
            lines: null | components["schemas"]["InvoiceOrderLineRequest"][];
            /** @default false */
            issue?: boolean;
            payments?: null | components["schemas"]["SalePaymentRequest"][];
        };
        IsoCurrencyResponse: {
            code: string;
            /** Format: int32 */
            decimalPlaces: number | string;
        };
        IssueCertificateRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: string;
            taxCode: string;
            documentIds: string[];
            notes?: null | string;
        };
        IssuePurchaseDocumentRequest: {
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        IssueSalesDocumentRequest: {
            /** Format: uint32 */
            rowVersion: null | number | string;
            payments?: null | components["schemas"]["SalePaymentRequest"][];
        };
        JsonElement: unknown;
        KardexLineResponse: {
            /** Format: int64 */
            movementId: number | string;
            /** Format: date */
            postingDate: string;
            kind: string;
            sourceType: string;
            /** Format: uuid */
            sourceId: string;
            /** Format: uuid */
            locationId: null | string;
            lotNumber: null | string;
            /** Format: double */
            qtyBase: number | string;
            /** Format: double */
            unitCost: number | string;
            /** Format: double */
            value: number | string;
            /** Format: double */
            balanceQuantity: number | string;
            /** Format: double */
            balanceValue: number | string;
        };
        KardexResponse: {
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            warehouseId: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date */
            snapshotEnd: null | string;
            /** Format: double */
            openingQuantity: number | string;
            /** Format: double */
            openingValue: number | string;
            lines: components["schemas"]["KardexLineResponse"][];
            nextCursor: null | string;
            /** Format: date-time */
            dataAsOf: null | string;
        };
        KitComponentResponse: {
            /** Format: uuid */
            componentId: string;
            sku: string;
            name: string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        LegalReportFormatResponse: {
            code: string;
            name: string;
            /** Format: int32 */
            year: null | number | string;
            /** Format: int32 */
            version: number | string;
        };
        LegalReportResponse: {
            code: string;
            name: string;
            period: string;
            formats: components["schemas"]["LegalReportFormatResponse"][];
        };
        LimitDefinitionResponse: {
            key: string;
            kind: string;
            descriptionKey: string;
        };
        LineLotResponse: {
            /** Format: uuid */
            productId: string;
            lotNumber: string;
            /** Format: date */
            expiresOn: null | string;
            /** Format: double */
            quantity: number | string;
            reserved: boolean;
        };
        LinkedLineResponse: {
            /** Format: uuid */
            lineId: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            linked: number | string;
            /** Format: double */
            pending: number | string;
        };
        LocalizationPackageResponse: {
            code: string;
            version: string;
            country: string;
            taxIdTypes: components["schemas"]["TaxIdTypeResponse"][];
            companyAttributes: components["schemas"]["CompanyAttributeResponse"][];
        };
        LocationResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            warehouseId: string;
            /** Format: uuid */
            parentId: null | string;
            code: string;
            name: string;
            isActive: boolean;
            hasChildren: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        MenuItemResponse: {
            code: string;
            parentCode: null | string;
            label: string;
            icon: string;
            route: null | string;
            keywords: string[];
        };
        MenuResponse: {
            items: components["schemas"]["MenuItemResponse"][];
        };
        MenuSettingResponse: {
            code: string;
            parentCode: null | string;
            icon: string;
            route: null | string;
            defaultLabel: string;
            label: null | string;
            hidden: boolean;
            canHide: boolean;
            /** Format: int32 */
            defaultPosition: number | string;
        };
        MenuSettingsResponse: {
            version: string;
            items: components["schemas"]["MenuSettingResponse"][];
        };
        MenuShortcutsResponse: {
            favorites: string[];
            recents: string[];
        };
        MetricUsageResponse: {
            metric: string;
            /** Format: int64 */
            included: null | number | string;
            months: components["schemas"]["UsageMonthResponse"][];
        };
        NamedCodeResponse: {
            code: string;
            name: string;
        };
        NoBody: Record<string, never>;
        NumberingAlertsResponse: {
            items: components["schemas"]["NumberingSeriesResponse"][];
        };
        NumberingSeriesResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            documentType: string;
            code: string;
            prefix: string;
            /** Format: int64 */
            rangeFrom: number | string;
            /** Format: int64 */
            rangeTo: null | number | string;
            /** Format: int64 */
            nextNumber: number | string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            isFiscal: boolean;
            /** Format: int32 */
            alertPercent: null | number | string;
            /** Format: int32 */
            alertDays: null | number | string;
            isActive: boolean;
            inUse: boolean;
            /** Format: int64 */
            remaining: null | number | string;
            alerts: string[];
            /** Format: int32 */
            version: number | string;
            numberPeriod?: null | string;
            /** Format: int32 */
            numberDigits?: null | number | string;
        };
        OpenCashSessionRequest: {
            /** Format: uuid */
            registerId: string;
            opening: null | components["schemas"]["CashAmountRequest"][];
        };
        OpenItemDetailResponse: {
            item: components["schemas"]["OpenItemResponse"];
            installments: components["schemas"]["InstallmentResponse"][];
            allocations: components["schemas"]["AllocationResponse"][];
        };
        OpenItemResponse: {
            /** Format: uuid */
            id: string;
            side: string;
            nature: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: string;
            sourceType: string;
            /** Format: uuid */
            sourceId: string;
            number: null | string;
            /** Format: date */
            documentDate: string;
            /** Format: date */
            dueDate: string;
            currency: string;
            /** Format: double */
            amount: number | string;
            /** Format: double */
            applied: number | string;
            /** Format: double */
            balance: number | string;
            baseCurrency: string;
            /** Format: double */
            baseAmount: number | string;
            /** Format: double */
            baseApplied: number | string;
            indexed: boolean;
            documentCurrency: null | string;
            cancelled: boolean;
            partyName: null | string;
        };
        OrderFromRequisitionLineRequest: {
            /** Format: uuid */
            requisitionLineId: string;
            /** Format: double */
            quantity: null | number | string;
            /** Format: double */
            unitPrice: number | string;
        };
        OrderFromRequisitionRequest: {
            /** Format: uuid */
            requisitionId: string;
            /** Format: uuid */
            supplierId: string;
            lines: components["schemas"]["OrderFromRequisitionLineRequest"][];
            currency?: null | string;
            /** @default false */
            issue?: boolean;
        };
        OrderTransitionRequest: {
            reason: string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        OrganizationContextResponse: {
            companies: components["schemas"]["ContextCompanyResponse"][];
            branches: components["schemas"]["ContextBranchResponse"][];
            warehouses: components["schemas"]["ContextWarehouseResponse"][];
        };
        OrganizationOptionsResponse: {
            countries: string[];
            currencies: string[];
            documentTypes: string[];
            localizationPackages: components["schemas"]["LocalizationPackageResponse"][];
        };
        ParameterChangeResponse: {
            value: string;
            /** Format: date-time */
            validFrom: string;
            setBy: null | string;
            /** Format: date-time */
            validTo: null | string;
            closedBy: null | string;
        };
        ParameterHistoryResponse: {
            changes: components["schemas"]["ParameterChangeResponse"][];
        };
        ParameterListResponse: {
            parameters: components["schemas"]["ParameterResponse"][];
        };
        ParameterResponse: {
            key: string;
            module: string;
            nameKey: string;
            kind: string;
            level: string;
            value: string;
            defaultValue: string;
            source: null | string;
            /** Format: uuid */
            valueId: null | string;
            minimum: null | string;
            maximum: null | string;
            options: string[];
        };
        PartyAddressResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            line: string;
            countryCode: string;
            municipalityCode: null | string;
            municipalityName: null | string;
            postalCode: null | string;
            isPrimary: boolean;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PartyContactResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            position: null | string;
            email: null | string;
            phone: null | string;
            isPrimary: boolean;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PartyDetailResponse: {
            party: components["schemas"]["PartyResponse"];
            roles: components["schemas"]["PartyRoleResponse"][];
            contacts: components["schemas"]["PartyContactResponse"][];
            addresses: components["schemas"]["PartyAddressResponse"][];
        };
        PartyIdTypeResponse: {
            code: string;
            name: string;
            country: null | string;
            kinds: string[];
            hasCheckDigit: boolean;
            digitsOnly: boolean;
            help: null | string;
        };
        PartyListItemResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: null | string;
            kind: string;
            idType: string;
            idNumber: string;
            idCheckDigit: null | string;
            displayName: string;
            tradeName: null | string;
            isActive: boolean;
            roles: string[];
        };
        PartyOptionsResponse: {
            perCompany: boolean;
            idTypes: components["schemas"]["PartyIdTypeResponse"][];
            roles: string[];
            currencies: string[];
            priceLists: components["schemas"]["PriceListResponse"][];
            taxAttributes: components["schemas"]["TaxAttributeDefinitionResponse"][];
        };
        PartyResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: null | string;
            kind: string;
            idType: string;
            idNumber: string;
            idCheckDigit: null | string;
            firstName: null | string;
            middleName: null | string;
            lastName: null | string;
            secondLastName: null | string;
            legalName: null | string;
            tradeName: null | string;
            displayName: string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PartyRoleResponse: {
            role: string;
            isActive: boolean;
            /** Format: int32 */
            paymentTermDays: null | number | string;
            /** Format: uuid */
            priceListId: null | string;
            /** Format: double */
            creditLimit: null | number | string;
            creditCurrency: null | string;
            /** Format: double */
            creditUsed: null | number | string;
            /** Format: double */
            creditAvailable: null | number | string;
            /** Format: uuid */
            salespersonId: null | string;
            salespersonName: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PartyTaxAttributeResponse: {
            /** Format: uuid */
            id: string;
            key: string;
            value: string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            isVoided: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PartyTaxAttributesResponse: {
            items: components["schemas"]["PartyTaxAttributeResponse"][];
        };
        PaymentLineRequest: {
            method: string;
            /** Format: double */
            amount: number | string;
            currency: null | string;
            /** Format: double */
            rate: null | number | string;
            reference: null | string;
        };
        PaymentLineResponse: {
            /** Format: int32 */
            lineNumber: number | string;
            method: string;
            currency: string;
            /** Format: double */
            amount: number | string;
            /** Format: double */
            rate: number | string;
            /** Format: double */
            paymentAmount: number | string;
            /** Format: double */
            baseAmount: number | string;
            reference: null | string;
        };
        PaymentRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: string;
            currency: null | string;
            /** Format: date */
            date: null | string;
            lines: components["schemas"]["PaymentLineRequest"][];
            applications: null | components["schemas"]["ApplicationRequest"][];
            notes: null | string;
        };
        PaymentResponse: {
            payment: components["schemas"]["PaymentSummaryResponse"];
            notes: null | string;
            lines: components["schemas"]["PaymentLineResponse"][];
            taxes: components["schemas"]["PaymentTaxResponse"][];
            credit: components["schemas"]["OpenItemResponse"];
            allocations: components["schemas"]["AllocationResponse"][];
        };
        PaymentSummaryResponse: {
            /** Format: uuid */
            id: string;
            kind: string;
            number: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: string;
            /** Format: date */
            date: string;
            currency: string;
            /** Format: double */
            amount: number | string;
            baseCurrency: string;
            /** Format: double */
            rate: number | string;
            /** Format: double */
            baseAmount: number | string;
            partyName: null | string;
            /** Format: uuid */
            cashSessionId: null | string;
        };
        PaymentTaxResponse: {
            /** Format: int32 */
            lineNumber: number | string;
            taxCode: string;
            /** Format: double */
            rate: number | string;
            /** Format: double */
            taxBase: number | string;
            /** Format: double */
            amount: number | string;
            /** Format: double */
            baseAmount: number | string;
        };
        PaymentTermsRequest: {
            kind: string;
            /**
             * Format: int32
             * @default 0
             */
            creditDays?: number | string;
            /**
             * Format: int32
             * @default 0
             */
            installmentCount?: number | string;
            /**
             * Format: int32
             * @default 0
             */
            intervalDays?: number | string;
        };
        PendingCertificateResponse: {
            /** Format: uuid */
            documentId: string;
            documentType: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: string;
            supplierName: null | string;
            number: null | string;
            controlNumber: null | string;
            /** Format: date */
            date: string;
            currency: string;
            taxes: components["schemas"]["PendingCertificateTaxResponse"][];
        };
        PendingCertificateTaxResponse: {
            taxCode: string;
            /** Format: double */
            withheld: number | string;
        };
        PendingLineResponse: {
            /** Format: uuid */
            lineId: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: double */
            ordered: number | string;
            /** Format: double */
            invoiced: number | string;
            /** Format: double */
            pending: number | string;
        };
        PeriodResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: date */
            startsOn: string;
            /** Format: date */
            endsOn: string;
            status: string;
            /** Format: date-time */
            closedAt: string;
            /** Format: uuid */
            closedBy: string;
            /** Format: date-time */
            reopenedAt: null | string;
            /** Format: uuid */
            reopenedBy: null | string;
            reopenReason: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PermissionResponse: {
            name: string;
            module: string;
            descriptionKey: string;
            includedInPlan: boolean;
            administersTenant: boolean;
        };
        PlanCatalogResponse: {
            modules: components["schemas"]["ProductModuleResponse"][];
            features: components["schemas"]["ProductFeatureResponse"][];
            plans: components["schemas"]["PlanResponse"][];
            addOns: components["schemas"]["AddOnResponse"][];
        };
        PlanPeriodResponse: {
            planCode: string;
            /** Format: date-time */
            validFrom: string;
            /** Format: date-time */
            validTo: null | string;
        };
        PlanResponse: {
            code: string;
            nameKey: string;
            modules: string[];
            features: string[];
            included: components["schemas"]["IncludedLimits"];
        };
        PredefinedRolesResponse: {
            items: components["schemas"]["RoleSummaryResponse"][];
        };
        PriceListResponse: {
            /** Format: uuid */
            id: string;
            name: string;
        };
        PriceListsResponse: {
            items: components["schemas"]["CatalogPriceListResponse"][];
            currencies: string[];
        };
        PriceResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            priceListId: string;
            /** Format: uuid */
            productId: string;
            unit: string;
            /** Format: double */
            minQuantity: number | string;
            /** Format: double */
            price: number | string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            isVoided: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PriceRowResponse: {
            price: components["schemas"]["PriceResponse"];
            sku: string;
            productName: string;
        };
        ProblemDetails: {
            type?: null | string;
            title?: null | string;
            /** Format: int32 */
            status?: null | number | string;
            detail?: null | string;
            instance?: null | string;
        };
        ProductCostResponse: {
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            warehouseId: null | string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            value: number | string;
            /** Format: double */
            averageCost: number | string;
            /** Format: double */
            lastCost: number | string;
            /** Format: date */
            recostFrom: null | string;
        };
        ProductDetailResponse: {
            product: components["schemas"]["ProductResponse"];
            parent: null | components["schemas"]["ProductListItemResponse"];
            units: components["schemas"]["ProductUnitResponse"][];
            barcodes: components["schemas"]["BarcodeResponse"][];
            variants: components["schemas"]["ProductResponse"][];
            components: components["schemas"]["KitComponentResponse"][];
        };
        ProductFeatureResponse: {
            code: string;
            moduleCode: string;
            nameKey: string;
        };
        ProductListItemResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            parentId: null | string;
            sku: string;
            name: string;
            type: string;
            baseUnit: string;
            /** Format: uuid */
            categoryId: null | string;
            isActive: boolean;
            tracksLots: boolean;
            tracksSerials: boolean;
            tracksExpiry: boolean;
        };
        ProductLookupResponse: {
            /** Format: uuid */
            productId: string;
            sku: string;
            name: string;
            type: string;
            unit: string;
            baseUnit: string;
            /** Format: double */
            unitPrice: null | number | string;
            priceCurrency: string;
            priceIncludesTax: boolean;
            /** Format: double */
            available: null | number | string;
            byBarcode: boolean;
        };
        ProductModuleResponse: {
            code: string;
            nameKey: string;
            isCore: boolean;
        };
        ProductResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            parentId: null | string;
            sku: string;
            name: string;
            /** Format: uuid */
            categoryId: null | string;
            type: string;
            baseUnit: string;
            tracksLots: boolean;
            tracksSerials: boolean;
            tracksExpiry: boolean;
            isWeighable: boolean;
            costingMethod: string;
            taxCategory: null | string;
            withholdingCategory: null | string;
            isActive: boolean;
            attributes: components["schemas"]["VariantAttributeDto"][];
            /** Format: uint32 */
            rowVersion: number | string;
        };
        ProductUnitResponse: {
            unit: string;
            /** Format: double */
            factor: number | string;
            forPurchase: boolean;
            forSale: boolean;
            forStock: boolean;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        PublishRuleSetRequest: {
            reason: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        PurchaseApprovalContext: {
            documentNumber: null | string;
            /** Format: double */
            documentTotal: number | string;
            documentCurrency: string;
            supplierName: null | string;
            requestedByName: null | string;
        };
        PurchaseApprovalResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            documentId: string;
            /** Format: double */
            requestedAmount: number | string;
            currency: string;
            rules: string;
            status: string;
            /** Format: uuid */
            requestedBy: string;
            /** Format: date-time */
            requestedAt: string;
            /** Format: uuid */
            decidedBy: null | string;
            /** Format: date-time */
            decidedAt: null | string;
            note: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
            context?: null | components["schemas"]["PurchaseApprovalContext"];
        };
        PurchaseCreditNoteLineRequest: {
            /** Format: uuid */
            invoiceLineId: string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            unitPrice?: null | number | string;
        };
        PurchaseCreditNoteRequest: {
            /** Format: uuid */
            invoiceId: string;
            supplierNumber: null | string;
            /** Format: date */
            supplierDate: null | string;
            reason: string;
            lines: null | components["schemas"]["PurchaseCreditNoteLineRequest"][];
            /** @default false */
            issue?: boolean;
            controlNumber?: null | string;
        };
        PurchaseDocumentRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: null | string;
            lines: components["schemas"]["PurchaseLineRequest"][];
            /** Format: uuid */
            warehouseId?: null | string;
            currency?: null | string;
            /** Format: date */
            documentDate?: null | string;
            notes?: null | string;
            supplierNumber?: null | string;
            /** Format: date */
            supplierDate?: null | string;
            /** @default false */
            issue?: boolean;
            controlNumber?: null | string;
        };
        PurchaseDocumentResponse: {
            header: components["schemas"]["PurchaseDocumentSummary"];
            notes: null | string;
            statusReason: null | string;
            supplierNumber: null | string;
            /** Format: date */
            supplierDate: null | string;
            /** Format: uuid */
            correctedDocumentId: null | string;
            correctedNumber: null | string;
            reason: null | string;
            lines: components["schemas"]["PurchaseLineResponse"][];
            taxes: components["schemas"]["PurchaseTaxResponse"][];
            approvals: components["schemas"]["PurchaseApprovalResponse"][];
            pending: null | components["schemas"]["PurchasePendingLineResponse"][];
            controlNumber?: null | string;
        };
        PurchaseDocumentSummary: {
            /** Format: uuid */
            id: string;
            type: string;
            status: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: null | string;
            number: null | string;
            /** Format: date */
            documentDate: null | string;
            /** Format: date-time */
            issuedAt: null | string;
            currency: string;
            baseCurrency: string;
            /** Format: double */
            exchangeRate: number | string;
            /** Format: double */
            subtotal: number | string;
            /** Format: double */
            discountTotal: number | string;
            /** Format: double */
            netTotal: number | string;
            /** Format: double */
            taxTotal: number | string;
            /** Format: double */
            withholdingTotal: number | string;
            /** Format: double */
            total: number | string;
            /** Format: double */
            payableTotal: number | string;
            /** Format: double */
            baseTotal: number | string;
            /** Format: uint32 */
            rowVersion: number | string;
            supplierName?: null | string;
            /** Format: double */
            ordered?: null | number | string;
            /** Format: double */
            received?: null | number | string;
            /** Format: int32 */
            pendingLines?: null | number | string;
            /** Format: double */
            quantity?: null | number | string;
        };
        PurchaseInvoiceLineRequest: {
            /** Format: uuid */
            receiptLineId: string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            unitPrice?: null | number | string;
        };
        PurchaseLineRequest: {
            /** Format: uuid */
            productId: string;
            /** Format: double */
            quantity: number | string;
            unit?: null | string;
            /** Format: double */
            unitPrice?: null | number | string;
            /**
             * Format: double
             * @default 0
             */
            discountPercent?: number | string;
            /** Format: uuid */
            warehouseId?: null | string;
            description?: null | string;
            lotNumber?: null | string;
            /** Format: date */
            expiresOn?: null | string;
            serials?: null | string[];
        };
        PurchaseLineResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: uuid */
            productId: null | string;
            /** Format: uuid */
            variantId: null | string;
            description: string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: double */
            quantityBase: number | string;
            /** Format: double */
            unitPrice: number | string;
            /** Format: double */
            discountPercent: number | string;
            /** Format: double */
            net: number | string;
            /** Format: double */
            taxTotal: number | string;
            /** Format: double */
            total: number | string;
            taxCategory: null | string;
            withholdingCategory: null | string;
            /** Format: uuid */
            warehouseId: null | string;
            /** Format: uuid */
            locationId: null | string;
            lotNumber: null | string;
            /** Format: date */
            expiresOn: null | string;
            serials: string[];
            /** Format: uuid */
            sourceLineId: null | string;
            cost: null | components["schemas"]["ReceiptCostResponse"];
            match: null | components["schemas"]["InvoiceMatchResponse"];
        };
        PurchasePendingLineResponse: {
            /** Format: uuid */
            lineId: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            done: number | string;
            /** Format: double */
            pending: number | string;
        };
        PurchaseProductResponse: {
            /** Format: uuid */
            productId: string;
            sku: string;
            name: string;
            type: string;
            unit: string;
            baseUnit: string;
            tracksLots: boolean;
            tracksExpiry: boolean;
            tracksSerials: boolean;
            byBarcode: boolean;
        };
        PurchaseReceiptLineRequest: {
            /** Format: uuid */
            orderLineId: string;
            /** Format: double */
            quantity: number | string;
            lotNumber?: null | string;
            /** Format: date */
            expiresOn?: null | string;
            serials?: null | string[];
            /** Format: uuid */
            warehouseId?: null | string;
            /** Format: uuid */
            locationId?: null | string;
        };
        PurchaseReturnLineRequest: {
            /** Format: uuid */
            receiptLineId: string;
            /** Format: double */
            quantity: number | string;
            serials?: null | string[];
        };
        PurchaseReturnRequest: {
            /** Format: uuid */
            receiptId: string;
            reason: string;
            lines: null | components["schemas"]["PurchaseReturnLineRequest"][];
            /** @default false */
            issue?: boolean;
        };
        PurchaseTaxResponse: {
            taxCode: string;
            /** Format: double */
            rate: number | string;
            isWithholding: boolean;
            /** Format: double */
            base: number | string;
            /** Format: double */
            amount: number | string;
        };
        RateDocument: {
            /** Format: uuid */
            id: string;
            documentType: string;
            number: string;
            /** Format: date */
            date: string;
        };
        RateTypeListResponse: {
            items: components["schemas"]["RateTypeResponse"][];
            providers: string[];
            currencies: string[];
        };
        RateTypeResponse: {
            code: string;
            name: null | string;
            providerCode: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        ReceiptConversionResponse: {
            /** Format: double */
            amount: number | string;
            /** Format: double */
            rate: number | string;
        };
        ReceiptCostResponse: {
            /** Format: double */
            purchaseUnitCost: number | string;
            /** Format: double */
            additionalUnitCost: number | string;
            /** Format: double */
            unitCost: number | string;
            /** Format: double */
            value: number | string;
        };
        ReceiptLineRequest: {
            /** Format: uuid */
            lineId: string;
            /** Format: double */
            quantity: number | string;
        };
        ReceiptRequest: {
            /** Format: uuid */
            orderId: string;
            lines: null | components["schemas"]["PurchaseReceiptLineRequest"][];
            notes?: null | string;
            /** @default false */
            issue?: boolean;
        };
        ReceiptScanResponse: {
            /** Format: uuid */
            orderLineId: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: uuid */
            productId: string;
            description: string;
            unit: string;
            /** Format: double */
            quantityPerScan: number | string;
            /** Format: double */
            pending: number | string;
            tracksLots: boolean;
            tracksExpiry: boolean;
            tracksSerials: boolean;
        };
        ReceiveTransferRequest: {
            /** Format: date */
            postingDate: null | string;
            lines: components["schemas"]["ReceiptLineRequest"][];
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        ReconcileCountRequest: {
            uncountedAsZero: boolean;
        };
        RegisterCommissionRateRequest: {
            /** Format: uuid */
            salespersonId: null | string;
            /** Format: double */
            percent: null | number | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
        };
        RegisterPriceRequest: {
            /** Format: uuid */
            priceListId: null | string;
            /** Format: uuid */
            productId: null | string;
            unit: null | string;
            /** Format: double */
            minQuantity: null | number | string;
            /** Format: double */
            price: null | number | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
        };
        RegisterRateRequest: {
            from: null | string;
            to: null | string;
            rateType: null | string;
            /** Format: date */
            valueDate: null | string;
            /** Format: time */
            valueTime: null | string;
            /** Format: double */
            rate: null | number | string;
        };
        RegisterTaxAttributeRequest: {
            key: null | string;
            value: null | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
        };
        RegisterWithholdingRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: string;
            taxCode: string;
            number: string;
            /** Format: date */
            certificateDate: string;
            lines: components["schemas"]["WithholdingLineRequest"][];
            notes?: null | string;
        };
        RenameRuleSetRequest: {
            name: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        ReopenPeriodRequest: {
            /** Format: uuid */
            companyId: string;
            /** Format: date */
            month: string;
            reason: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        ReplacePurchaseDocumentRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            supplierId: null | string;
            lines: null | components["schemas"]["PurchaseLineRequest"][];
            /** Format: uint32 */
            rowVersion: null | number | string;
            /** Format: uuid */
            warehouseId?: null | string;
            currency?: null | string;
            /** Format: date */
            documentDate?: null | string;
            notes?: null | string;
            supplierNumber?: null | string;
            /** Format: date */
            supplierDate?: null | string;
            controlNumber?: null | string;
        };
        ReplaceSalesDocumentRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: null | string;
            payment: components["schemas"]["PaymentTermsRequest"];
            lines: null | components["schemas"]["SalesLineRequest"][];
            /** Format: uint32 */
            rowVersion: null | number | string;
            /** Format: uuid */
            warehouseId?: null | string;
            currency?: null | string;
            referenceCurrency?: null | string;
            /** Format: uuid */
            salespersonId?: null | string;
            /**
             * Format: double
             * @default 0
             */
            globalDiscountPercent?: number | string;
            /** Format: date */
            validUntil?: null | string;
            /** Format: date */
            documentDate?: null | string;
            notes?: null | string;
            /** @default false */
            withoutSalesperson?: boolean;
        };
        ReplenishmentReportResponse: {
            /** Format: date-time */
            dataAsOf: null | string;
            items: components["schemas"]["ReplenishmentReportRow"][];
            nextCursor: null | string;
        };
        ReplenishmentReportRow: {
            /** Format: uuid */
            productId: string;
            sku: null | string;
            name: null | string;
            unit: null | string;
            /** Format: uuid */
            warehouseId: string;
            warehouseCode: null | string;
            warehouseName: null | string;
            /** Format: double */
            minQuantity: number | string;
            /** Format: double */
            maxQuantity: null | number | string;
            /** Format: double */
            onHand: number | string;
            /** Format: double */
            reserved: number | string;
            /** Format: double */
            available: number | string;
            /** Format: double */
            inTransit: number | string;
            /** Format: double */
            onOrder: number | string;
            /** Format: double */
            suggested: number | string;
        };
        ReportResponseOfAgingReportRowAndAgingReportTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["AgingReportRow"][];
            totals: null | components["schemas"]["AgingReportTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfCommissionMovementReportRowAndCommissionMovementReportTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["CommissionMovementReportRow"][];
            totals: null | components["schemas"]["CommissionMovementReportTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfCommissionReportRowAndCommissionReportTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["CommissionReportRow"][];
            totals: null | components["schemas"]["CommissionReportTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfSalesReportRowAndSalesReportTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["SalesReportRow"][];
            totals: null | components["schemas"]["SalesReportTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfStockMovementsRowAndStockMovementsTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["StockMovementsRow"][];
            totals: null | components["schemas"]["StockMovementsTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfStockTurnoverRowAndStockTurnoverTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["StockTurnoverRow"][];
            totals: null | components["schemas"]["StockTurnoverTotals"];
            nextCursor: null | string;
        };
        ReportResponseOfStockValuationRowAndStockValuationTotals: {
            currency: string;
            /** Format: date */
            from: string;
            /** Format: date */
            to: string;
            /** Format: date-time */
            dataAsOf: null | string;
            building: boolean;
            items: components["schemas"]["StockValuationRow"][];
            totals: null | components["schemas"]["StockValuationTotals"];
            nextCursor: null | string;
        };
        RequestApprovalRequest: {
            kind: string;
            note: null | string;
        };
        RequestPurchaseApprovalRequest: {
            note: null | string;
        };
        ResolvedPriceResponse: {
            /** Format: uuid */
            priceId: string;
            /** Format: uuid */
            priceListId: string;
            priceListName: string;
            /** Format: double */
            unitPrice: number | string;
            currency: string;
            includesTax: boolean;
            /** Format: double */
            minQuantity: number | string;
            pricedUnit: string;
            /** Format: double */
            baseQuantity: number | string;
        };
        ReturnLineRequest: {
            /** Format: uuid */
            creditNoteLineId: string;
            /** Format: double */
            quantity: number | string;
        };
        ReturnRequest: {
            /** Format: uuid */
            creditNoteId: string;
            lines: null | components["schemas"]["ReturnLineRequest"][];
            /** @default false */
            issue?: boolean;
        };
        RevaluationLineResponse: {
            /** Format: uuid */
            openItemId: string;
            /** Format: uuid */
            partyId: string;
            side: string;
            nature: string;
            currency: string;
            /** Format: double */
            balance: number | string;
            /** Format: double */
            rate: number | string;
            /** Format: double */
            carriedBase: number | string;
            /** Format: double */
            revaluedBase: number | string;
            /** Format: double */
            difference: number | string;
        };
        RevaluationRequest: {
            /** Format: uuid */
            companyId: string;
            /** Format: date */
            asOf: string;
        };
        RevaluationResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            isReversal: boolean;
            /** Format: date */
            postingDate: string;
            /** Format: uuid */
            reversesId: null | string;
            baseCurrency: string;
            /** Format: double */
            difference: number | string;
            lines: components["schemas"]["RevaluationLineResponse"][];
        };
        RevaluationRunResponse: {
            /** Format: uuid */
            revaluationId: string;
            /** Format: uuid */
            reversalId: string;
            /** Format: int32 */
            lines: number | string;
            /** Format: double */
            difference: number | string;
        };
        ReverseAllocationRequest: {
            reason: null | string;
            /** Format: date */
            date: null | string;
        };
        ReviewAdjustmentRequest: {
            reason: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        ReviewCashSessionRequest: {
            note: string;
        };
        RoleLimitDto: {
            key: null | string;
            /** Format: double */
            maximum: null | number | string;
            currency: null | string;
        };
        RoleResponse: {
            /** Format: uuid */
            id: string;
            templateKey: null | string;
            name: string;
            description: null | string;
            permissions: string[];
            limits: components["schemas"]["RoleLimitDto"][];
            /** Format: uint32 */
            version: number | string;
        };
        RoleSummaryResponse: {
            /** Format: uuid */
            id: string;
            templateKey: null | string;
            name: string;
            description: null | string;
            /** Format: int32 */
            permissionCount: number | string;
        };
        RuleDefinitionListResponse: {
            items: components["schemas"]["RuleDefinitionResponse"][];
        };
        RuleDefinitionResponse: {
            key: string;
            attributes: components["schemas"]["RuleFieldResponse"][];
            outcome: components["schemas"]["RuleFieldResponse"][];
        };
        RuleDifferenceResponse: {
            kind: string;
            ruleCode: string;
            before: null | components["schemas"]["JsonElement"];
            after: null | components["schemas"]["JsonElement"];
        };
        RuleFieldResponse: {
            key: string;
            kind: string;
            required: boolean;
            options: string[];
            unitField: null | string;
        };
        RuleResponse: {
            /** Format: uuid */
            id: string;
            code: string;
            description: null | string;
            /** Format: int32 */
            priority: number | string;
            combination: string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            condition: null | components["schemas"]["JsonElement"];
            outcome: components["schemas"]["JsonElement"];
        };
        RuleSetSummaryResponse: {
            code: string;
            name: string;
            definitionKey: string;
            /** Format: uuid */
            latestVersionId: string;
            /** Format: int32 */
            publishedVersion: null | number | string;
            /** Format: int32 */
            draftVersion: null | number | string;
        };
        RuleSetVersionResponse: {
            /** Format: uuid */
            id: string;
            code: string;
            /** Format: int32 */
            version: number | string;
            name: string;
            definitionKey: string;
            status: string;
            /** Format: date-time */
            publishedAt: null | string;
            publishedBy: null | string;
            publishReason: null | string;
            rules: components["schemas"]["RuleResponse"][];
            /** Format: uint32 */
            rowVersion: number | string;
        };
        RuleSetVersionSummaryResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            version: number | string;
            name: string;
            status: string;
            /** Format: date-time */
            publishedAt: null | string;
            publishedBy: null | string;
            publishReason: null | string;
        };
        SalePaymentRequest: {
            method: string;
            /** Format: double */
            amount: number | string;
            currency?: null | string;
            /** Format: double */
            rate?: null | number | string;
            reference?: null | string;
        };
        SaleReceiptResponse: {
            /** Format: uuid */
            id: string;
            number: string;
        };
        SalesDocumentRequest: {
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: null | string;
            payment: components["schemas"]["PaymentTermsRequest"];
            lines: components["schemas"]["SalesLineRequest"][];
            /** Format: uuid */
            warehouseId?: null | string;
            currency?: null | string;
            referenceCurrency?: null | string;
            /** Format: uuid */
            salespersonId?: null | string;
            /**
             * Format: double
             * @default 0
             */
            globalDiscountPercent?: number | string;
            /** Format: date */
            validUntil?: null | string;
            /** Format: date */
            documentDate?: null | string;
            notes?: null | string;
            /** @default false */
            issue?: boolean;
            /** @default false */
            withoutSalesperson?: boolean;
            payments?: null | components["schemas"]["SalePaymentRequest"][];
        };
        SalesDocumentResponse: {
            header: components["schemas"]["SalesDocumentSummary"];
            notes: null | string;
            statusReason: null | string;
            paymentKind: string;
            /** Format: int32 */
            creditDays: number | string;
            /** Format: int32 */
            installmentCount: number | string;
            /** Format: int32 */
            intervalDays: number | string;
            /** Format: uuid */
            salespersonId: null | string;
            /** Format: uuid */
            priceListId: null | string;
            /** Format: double */
            globalDiscountPercent: number | string;
            /** Format: date */
            validUntil: null | string;
            lines: components["schemas"]["SalesLineResponse"][];
            taxes: components["schemas"]["SalesTaxResponse"][];
            installments: components["schemas"]["InstallmentResponse"][];
            approvals: components["schemas"]["ApprovalResponse"][];
            pending: null | components["schemas"]["PendingLineResponse"][];
            correction?: null | components["schemas"]["CorrectionResponse"];
            salespersonName?: null | string;
            receipt?: null | components["schemas"]["SaleReceiptResponse"];
        };
        SalesDocumentSummary: {
            /** Format: uuid */
            id: string;
            type: string;
            status: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: null | string;
            number: null | string;
            /** Format: date */
            documentDate: null | string;
            /** Format: date-time */
            issuedAt: null | string;
            currency: string;
            baseCurrency: string;
            /** Format: double */
            exchangeRate: number | string;
            referenceCurrency: null | string;
            /** Format: double */
            referenceRate: null | number | string;
            referenceRateFixed: boolean;
            /** Format: double */
            subtotal: number | string;
            /** Format: double */
            discountTotal: number | string;
            /** Format: double */
            netTotal: number | string;
            /** Format: double */
            taxTotal: number | string;
            /** Format: double */
            withholdingTotal: number | string;
            /** Format: double */
            roundingAdjustment: number | string;
            /** Format: double */
            total: number | string;
            /** Format: double */
            payableTotal: number | string;
            /** Format: double */
            baseTotal: number | string;
            /** Format: double */
            referenceTotal: null | number | string;
            /** Format: uint32 */
            rowVersion: number | string;
            invoicing?: null | string;
            /** Format: double */
            units?: null | number | string;
            customerName?: null | string;
            customerIdNumber?: null | string;
            /** Format: date */
            dueDate?: null | string;
        };
        SalesIndicator: {
            /** Format: double */
            total: number | string;
            /** Format: int64 */
            documents: number | string;
            /** Format: double */
            previous: number | string;
        };
        SalesLineRequest: {
            /** Format: uuid */
            productId: string;
            /** Format: double */
            quantity: number | string;
            unit?: null | string;
            /** Format: double */
            unitPrice?: null | number | string;
            /**
             * Format: double
             * @default 0
             */
            discountPercent?: number | string;
            /**
             * Format: double
             * @default 0
             */
            discountAmount?: number | string;
            /** Format: uuid */
            warehouseId?: null | string;
            /** Format: uuid */
            locationId?: null | string;
            lotNumber?: null | string;
            description?: null | string;
        };
        SalesLineResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: uuid */
            productId: null | string;
            /** Format: uuid */
            variantId: null | string;
            description: string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: double */
            quantityBase: number | string;
            /** Format: double */
            unitPrice: number | string;
            /** Format: double */
            referenceUnitPrice: null | number | string;
            priceIncludesTax: boolean;
            isManualPrice: boolean;
            /** Format: double */
            discountPercent: number | string;
            /** Format: double */
            discountAmount: number | string;
            /** Format: double */
            gross: number | string;
            /** Format: double */
            discount: number | string;
            /** Format: double */
            net: number | string;
            /** Format: double */
            taxTotal: number | string;
            /** Format: double */
            total: number | string;
            taxCategory: null | string;
            withholdingCategory: null | string;
            /** Format: uuid */
            warehouseId: null | string;
            /** Format: uuid */
            sourceLineId: null | string;
            kitComponents: components["schemas"]["KitComponentResponse"][];
            lots: components["schemas"]["LineLotResponse"][];
            disposition?: null | string;
            /** Format: uuid */
            returnWarehouseId?: null | string;
        };
        SalesReportRow: {
            period: null | string;
            /** Format: uuid */
            id: null | string;
            code: null | string;
            name: null | string;
            unit: null | string;
            /** Format: int64 */
            documents: null | number | string;
            /** Format: double */
            quantity: null | number | string;
            /** Format: double */
            discount: null | number | string;
            /** Format: double */
            net: number | string;
            /** Format: double */
            tax: number | string;
            /** Format: double */
            total: number | string;
        };
        SalesReportTotals: {
            /** Format: int64 */
            rows: number | string;
            /** Format: int64 */
            documents: null | number | string;
            /** Format: double */
            discount: null | number | string;
            /** Format: double */
            net: number | string;
            /** Format: double */
            tax: number | string;
            /** Format: double */
            total: number | string;
        };
        SalesTaxResponse: {
            taxCode: string;
            /** Format: double */
            rate: number | string;
            isWithholding: boolean;
            /** Format: double */
            base: number | string;
            /** Format: double */
            amount: number | string;
        };
        SaveCategoryRequest: {
            name: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveCompanyRequest: {
            legalName: null | string;
            countryCode: null | string;
            baseCurrency: null | string;
            taxIdType: null | string;
            taxId: null | string;
            taxIdCheckDigit: null | string;
            localizationPackage: null | string;
            localizationVersion: null | string;
            ext: null | components["schemas"]["JsonElement"];
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveCurrencyRequest: {
            /** Format: int32 */
            decimalPlaces: null | number | string;
            rounding: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveImportMappingRequest: {
            definition: string;
            name: string;
            mapping: {
                [key: string]: string;
            };
        };
        SaveKitComponentRequest: {
            /** Format: double */
            quantity: null | number | string;
            unit: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveMenuItemRequest: {
            code: null | string;
            hidden: boolean;
            label: null | string;
        };
        SaveMenuRequest: {
            version: null | string;
            items: null | components["schemas"]["SaveMenuItemRequest"][];
        };
        SaveNumberingSeriesRequest: {
            /** Format: uuid */
            branchId: null | string;
            documentType: null | string;
            code: null | string;
            prefix: null | string;
            /** Format: int64 */
            rangeFrom: null | number | string;
            /** Format: int64 */
            rangeTo: null | number | string;
            /** Format: int64 */
            nextNumber: null | number | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            isFiscal: null | boolean;
            /** Format: int32 */
            alertPercent: null | number | string;
            /** Format: int32 */
            alertDays: null | number | string;
            isActive: null | boolean;
            /** Format: int32 */
            version: null | number | string;
            numberPeriod?: null | string;
            /** Format: int32 */
            numberDigits?: null | number | string;
        };
        SavePartyAddressRequest: {
            name: null | string;
            line: null | string;
            countryCode: null | string;
            municipalityCode: null | string;
            postalCode: null | string;
            isPrimary: null | boolean;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SavePartyContactRequest: {
            name: null | string;
            position: null | string;
            email: null | string;
            phone: null | string;
            isPrimary: null | boolean;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SavePartyRoleRequest: {
            isActive: null | boolean;
            /** Format: int32 */
            paymentTermDays: null | number | string;
            /** Format: uuid */
            priceListId: null | string;
            /** Format: double */
            creditLimit: null | number | string;
            creditCurrency: null | string;
            /** Format: uuid */
            salespersonId: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveProductUnitRequest: {
            /** Format: double */
            factor: null | number | string;
            forPurchase: null | boolean;
            forSale: null | boolean;
            forStock: null | boolean;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveRateTypeRequest: {
            name: null | string;
            providerCode: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveRuleRequest: {
            code: null | string;
            description: null | string;
            /** Format: int32 */
            priority: null | number | string;
            combination: null | string;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            condition: null | components["schemas"]["JsonElement"];
            outcome: null | components["schemas"]["JsonElement"];
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveStockLevelRequest: {
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            warehouseId: string;
            /** Format: double */
            minQuantity: number | string;
            /** Format: double */
            maxQuantity: null | number | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SaveVariantRequest: {
            sku: null | string;
            attributes: null | components["schemas"]["VariantAttributeDto"][];
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        SecurityPolicyResponse: {
            mfaRequired: boolean;
        };
        SegregationRuleResponse: {
            resourceType: string;
            descriptionKey: string;
            enforced: boolean;
        };
        SegregationRulesResponse: {
            items: components["schemas"]["SegregationRuleResponse"][];
        };
        SessionListResponse: {
            items: components["schemas"]["SessionResponse"][];
        };
        SessionResponse: {
            id: string;
            ipAddress: null | string;
            /** Format: date-time */
            startedAt: string;
            /** Format: date-time */
            lastAccessAt: string;
            isCurrent: boolean;
        };
        SetFlagRolloutRequest: {
            /** Format: int32 */
            percentage: null | number | string;
        };
        SetParameterRequest: {
            /** Format: uuid */
            companyId: null | string;
            /** Format: uuid */
            branchId: null | string;
            value: null | string;
            /** Format: uuid */
            valueId: null | string;
        };
        SetTenantFlagRequest: {
            enabled: null | boolean;
        };
        SimulateRequest: {
            cases: null | components["schemas"]["SimulationCaseRequest"][];
        };
        SimulationCaseRequest: {
            name: null | string;
            /** Format: date */
            date: null | string;
            context: null | components["schemas"]["JsonElement"];
            unitValues?: null | {
                [key: string]: number | string;
            };
        };
        SimulationCaseResponse: {
            name: string;
            /** Format: date */
            date: string;
            changed: boolean;
            reordered: boolean;
            draft: components["schemas"]["EvaluationResponse"];
            published: null | components["schemas"]["EvaluationResponse"];
            differences: components["schemas"]["RuleDifferenceResponse"][];
        };
        SimulationResponse: {
            /** Format: int32 */
            publishedVersion: null | number | string;
            cases: components["schemas"]["SimulationCaseResponse"][];
        };
        SourcePendingResponse: {
            /** Format: uuid */
            lineId: string;
            /** Format: int32 */
            lineNumber: number | string;
            description: string;
            unit: string;
            /** Format: double */
            quantity: number | string;
            /** Format: double */
            done: number | string;
            /** Format: double */
            pending: number | string;
        };
        StockAvailabilityResponse: {
            /** Format: uuid */
            productId: string;
            warehouses: components["schemas"]["WarehouseStockResponse"][];
        };
        StockBalanceResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            productId: string;
            sku: string;
            productName: string;
            unit: string;
            /** Format: uuid */
            warehouseId: string;
            warehouseCode: string;
            warehouseName: string;
            branchCode: string;
            /** Format: uuid */
            locationId: null | string;
            locationCode: null | string;
            locationName: null | string;
            lotNumber: null | string;
            /** Format: date */
            expiresOn: null | string;
            isExpired: boolean;
            /** Format: double */
            onHand: number | string;
            /** Format: double */
            reserved: number | string;
            /** Format: double */
            available: number | string;
            /** Format: double */
            inTransit: number | string;
        };
        StockIndicator: {
            /** Format: double */
            value: number | string;
            /** Format: int64 */
            products: number | string;
        };
        StockLevelResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            productId: string;
            sku: string;
            productName: string;
            unit: string;
            /** Format: uuid */
            warehouseId: string;
            warehouseCode: string;
            warehouseName: string;
            /** Format: double */
            minQuantity: number | string;
            /** Format: double */
            maxQuantity: null | number | string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        StockMovementsRow: {
            kind: string;
            /** Format: uuid */
            productId: null | string;
            sku: null | string;
            name: null | string;
            unit: null | string;
            /** Format: int64 */
            movements: number | string;
            /** Format: double */
            quantityIn: null | number | string;
            /** Format: double */
            quantityOut: null | number | string;
            /** Format: double */
            valueIn: number | string;
            /** Format: double */
            valueOut: number | string;
        };
        StockMovementsTotals: {
            /** Format: int64 */
            rows: number | string;
            /** Format: int64 */
            movements: number | string;
            /** Format: double */
            valueIn: number | string;
            /** Format: double */
            valueOut: number | string;
        };
        StockTurnoverRow: {
            /** Format: uuid */
            productId: string;
            sku: null | string;
            name: null | string;
            unit: null | string;
            /** Format: double */
            sold: number | string;
            /** Format: double */
            cost: number | string;
            /** Format: double */
            averageQuantity: number | string;
            /** Format: double */
            averageValue: number | string;
            /** Format: double */
            turnover: number | string;
            /** Format: double */
            daysOfStock: null | number | string;
        };
        StockTurnoverTotals: {
            /** Format: int64 */
            rows: number | string;
            /** Format: double */
            cost: number | string;
            /** Format: double */
            averageValue: number | string;
            /** Format: double */
            turnover: number | string;
            /** Format: double */
            daysOfStock: null | number | string;
        };
        StockValuationRow: {
            /** Format: uuid */
            id: string;
            code: null | string;
            name: null | string;
            unit: null | string;
            /** Format: double */
            quantity: null | number | string;
            /** Format: double */
            unitCost: null | number | string;
            /** Format: double */
            value: number | string;
        };
        StockValuationTotals: {
            /** Format: int64 */
            rows: number | string;
            /** Format: double */
            value: number | string;
        };
        /** Format: binary */
        Stream: string;
        SupportDocumentFromReceiptsRequest: {
            receiptIds: string[];
            lines: null | components["schemas"]["PurchaseInvoiceLineRequest"][];
            supplierNumber?: null | string;
            /** Format: date */
            supplierDate?: null | string;
            /** Format: date */
            documentDate?: null | string;
            /** @default false */
            issue?: boolean;
            controlNumber?: null | string;
        };
        TaxAttributeDefinitionResponse: {
            key: string;
            name: string;
            multiple: boolean;
            options: components["schemas"]["TaxAttributeOptionResponse"][];
        };
        TaxAttributeOptionResponse: {
            value: string;
            name: string;
        };
        TaxCategoriesResponse: {
            items: components["schemas"]["TaxCategoryResponse"][];
            withholdingItems: components["schemas"]["TaxCategoryResponse"][];
        };
        TaxCategoryResponse: {
            key: string;
            name: string;
        };
        TaxIdTypeResponse: {
            code: string;
            name: string;
            help: null | string;
        };
        TenantAddOnResponse: {
            /** Format: uuid */
            id: string;
            addOnCode: string;
            /** Format: int32 */
            quantity: number | string;
            /** Format: date-time */
            validFrom: string;
            /** Format: date-time */
            validTo: null | string;
            status: string;
        };
        TenantAdminRequest: {
            email: null | string;
            firstName: null | string;
            lastName: null | string;
        };
        TenantDetailResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            status: string;
            region: string;
            planCode: null | string;
            modules: string[];
            features: string[];
            included: components["schemas"]["IncludedLimits"];
            planHistory: components["schemas"]["PlanPeriodResponse"][];
            addOns: components["schemas"]["TenantAddOnResponse"][];
            exceptions: components["schemas"]["EntitlementExceptionResponse"][];
        };
        TenantFlagListResponse: {
            flags: components["schemas"]["TenantFlagResponse"][];
        };
        TenantFlagResponse: {
            name: string;
            descriptionKey: string;
            /** Format: int32 */
            percentage: number | string;
            decision: null | boolean;
            enabled: boolean;
        };
        TenantSummaryResponse: {
            /** Format: uuid */
            id: string;
            name: string;
            status: string;
            planCode: string;
            region: string;
        };
        TenantUsageResponse: {
            planCode: null | string;
            metrics: components["schemas"]["MetricUsageResponse"][];
        };
        TransferLineRequest: {
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            fromLocationId: null | string;
            /** Format: uuid */
            toLocationId: null | string;
            lotNumber: null | string;
            /** Format: double */
            quantity: number | string;
            unit: string;
        };
        TransferLineResponse: {
            /** Format: uuid */
            id: string;
            /** Format: int32 */
            lineNo: number | string;
            /** Format: uuid */
            productId: string;
            /** Format: uuid */
            fromLocationId: null | string;
            /** Format: uuid */
            toLocationId: null | string;
            lotNumber: null | string;
            /** Format: double */
            quantity: number | string;
            unit: string;
            /** Format: double */
            qtyBase: number | string;
            /** Format: double */
            dispatchValue: number | string;
            /** Format: double */
            unitCost: number | string;
            /** Format: double */
            receivedQty: number | string;
            /** Format: double */
            shortageQty: number | string;
            /** Format: double */
            pending: number | string;
        };
        TransferReceiptResponse: {
            /** Format: uuid */
            id: string;
            /** Format: date */
            postingDate: string;
            lines: components["schemas"]["ReceiptLineRequest"][];
        };
        TransferResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            originWarehouseId: string;
            /** Format: uuid */
            transitWarehouseId: string;
            /** Format: uuid */
            destinationWarehouseId: string;
            status: string;
            /** Format: date */
            dispatchDate: string;
            notes: null | string;
            /** Format: uuid */
            closingAdjustmentId: null | string;
            lines: components["schemas"]["TransferLineResponse"][];
            receipts: components["schemas"]["TransferReceiptResponse"][];
            /** Format: uint32 */
            rowVersion: number | string;
        };
        UnitResponse: {
            code: string;
            name: string;
            category: string;
            /** Format: double */
            factor: null | number | string;
            /** Format: int32 */
            decimals: number | string;
            isActive: boolean;
            /** Format: uuid */
            id: null | string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UnitsResponse: {
            items: components["schemas"]["UnitResponse"][];
            categories: string[];
        };
        UpdateBranchRequest: {
            code: null | string;
            name: null | string;
            address: null | string;
            municipalityCode: null | string;
            timeZone: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateCashRegisterRequest: {
            code: string;
            name: string;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateFiscalConnectionRequest: {
            settings: null | {
                [key: string]: string;
            };
            secrets: null | {
                [key: string]: string;
            };
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateLocationRequest: {
            /** Format: uuid */
            parentId: null | string;
            code: null | string;
            name: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdatePartyRequest: {
            kind: null | string;
            idType: null | string;
            idNumber: null | string;
            idCheckDigit: null | string;
            firstName: null | string;
            middleName: null | string;
            lastName: null | string;
            secondLastName: null | string;
            legalName: null | string;
            tradeName: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdatePriceListRequest: {
            name: null | string;
            pricesIncludeTax: null | boolean;
            isDefault: null | boolean;
            /** Format: date */
            validFrom: null | string;
            /** Format: date */
            validTo: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateProductRequest: {
            sku: null | string;
            name: null | string;
            /** Format: uuid */
            categoryId: null | string;
            tracksLots: null | boolean;
            tracksSerials: null | boolean;
            tracksExpiry: null | boolean;
            isWeighable: null | boolean;
            costingMethod: null | string;
            taxCategory: null | string;
            withholdingCategory: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateProfileRequest: {
            language: null | string;
            timeZone: null | string;
        };
        UpdateRoleRequest: {
            name: null | string;
            description: null | string;
            permissions: null | string[];
            limits: null | components["schemas"]["RoleLimitDto"][];
            /** Format: uint32 */
            version: null | number | string;
        };
        UpdateSecurityPolicyRequest: {
            mfaRequired: null | boolean;
        };
        UpdateSegregationRuleRequest: {
            enforced: null | boolean;
        };
        UpdateUnitRequest: {
            name: null | string;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UpdateWarehouseRequest: {
            code: null | string;
            name: null | string;
            type: null | string;
            allowsNegativeStock: null | boolean;
            isActive: null | boolean;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        UploadImportResponse: {
            job: components["schemas"]["ImportJobResponse"];
            preview: string[][];
            suggestedMapping: {
                [key: string]: string;
            };
            isTemplate: boolean;
            mappings: components["schemas"]["ImportMappingResponse"][];
        };
        UsageMonthResponse: {
            /** Format: date */
            period: string;
            /** Format: int64 */
            value: number | string;
            /** Format: date-time */
            alertedAt: null | string;
        };
        UserResponse: {
            /** Format: uuid */
            id: string;
            email: string;
            firstName: string;
            lastName: string;
            displayName: string;
            status: string;
            language: string;
            timeZone: string;
            isAdministrator: boolean;
            syncStatus: string;
            syncError: null | string;
            /** Format: date-time */
            invitationSentAt: null | string;
            /** Format: date-time */
            activatedAt: null | string;
            /** Format: date-time */
            blockedAt: null | string;
        };
        UserRoleListResponse: {
            items: components["schemas"]["UserRoleResponse"][];
        };
        UserRoleResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            roleId: string;
            templateKey: null | string;
            roleName: string;
            scopeKind: null | string;
            /** Format: uuid */
            scopeId: null | string;
        };
        ValidateImportRequest: {
            mapping: null | {
                [key: string]: string;
            };
            options: null | {
                [key: string]: string;
            };
            decimalSeparator: null | string;
            saveMappingAs: null | string;
        };
        ValueUnitResponse: {
            /** Format: uuid */
            id: string;
            code: string;
            /** Format: date */
            validFrom: string;
            /** Format: date */
            validTo: null | string;
            /** Format: double */
            value: number | string;
            rateCurrency: null | string;
            rateType: null | string;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        VariantAttributeDto: {
            name: null | string;
            value: null | string;
        };
        VoidCertificateRequest: {
            reason: string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        VoidSalesDocumentRequest: {
            reason: string;
            /** Format: uint32 */
            rowVersion: null | number | string;
        };
        VoidWithholdingRequest: {
            reason: string;
        };
        WarehouseResponse: {
            /** Format: uuid */
            id: string;
            /** Format: uuid */
            branchId: string;
            code: string;
            name: string;
            type: string;
            allowsNegativeStock: boolean;
            isActive: boolean;
            /** Format: uint32 */
            rowVersion: number | string;
        };
        WarehouseStockResponse: {
            /** Format: uuid */
            warehouseId: string;
            warehouseCode: string;
            warehouseName: string;
            /** Format: double */
            onHand: number | string;
            /** Format: double */
            reserved: number | string;
            /** Format: double */
            available: number | string;
            /** Format: double */
            inTransit: number | string;
        };
        WithholdingCertificateOption: {
            code: string;
            name: string;
        };
        WithholdingCertificateOptions: {
            companies: components["schemas"]["CompanyWithholdingCertificates"][];
        };
        WithholdingLineRequest: {
            /** Format: uuid */
            itemId: string;
            /** Format: double */
            taxBase: number | string;
            /** Format: double */
            amount: number | string;
        };
        WithholdingLineResponse: {
            /** Format: int32 */
            lineNumber: number | string;
            /** Format: uuid */
            itemId: string;
            documentType: string;
            /** Format: uuid */
            documentId: string;
            documentNumber: null | string;
            /** Format: date */
            documentDate: string;
            /** Format: double */
            taxBase: number | string;
            /** Format: double */
            amount: number | string;
        };
        WithholdingResponse: {
            header: components["schemas"]["WithholdingSummaryResponse"];
            /** Format: uuid */
            openItemId: string;
            notes: null | string;
            /** Format: date-time */
            voidedAt: null | string;
            voidReason: null | string;
            lines: components["schemas"]["WithholdingLineResponse"][];
        };
        WithholdingSummaryResponse: {
            /** Format: uuid */
            id: string;
            status: string;
            /** Format: uuid */
            companyId: string;
            /** Format: uuid */
            branchId: string;
            /** Format: uuid */
            partyId: string;
            partyName: null | string;
            taxCode: string;
            number: string;
            /** Format: date */
            certificateDate: string;
            /** Format: date */
            postingDate: string;
            currency: string;
            /** Format: double */
            amount: number | string;
        };
    };
    responses: never;
    parameters: never;
    requestBodies: never;
    headers: never;
    pathItems: never;
}
export type $defs = Record<string, never>;
export interface operations {
    GetCurrentIdentity: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CurrentIdentity"];
                };
            };
            /** @description Unauthorized */
            401: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
            /** @description Forbidden */
            403: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/problem+json": components["schemas"]["ProblemDetails"];
                };
            };
        };
    };
    GetAccessCatalog: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AccessCatalogResponse"];
                };
            };
        };
    };
    GetOwnUsage: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TenantUsageResponse"];
                };
            };
        };
    };
    ListRuleDefinitions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleDefinitionListResponse"];
                };
            };
        };
    };
    ListUnits: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UnitsResponse"];
                };
            };
        };
    };
    CreateUnit: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateUnitRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UnitResponse"];
                };
            };
        };
    };
    UpdateUnit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                unitId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateUnitRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UnitResponse"];
                };
            };
        };
    };
    ListProductCategories: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CategoriesResponse"];
                };
            };
        };
    };
    CreateProductCategory: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveCategoryRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CategoryResponse"];
                };
            };
        };
    };
    UpdateProductCategory: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                categoryId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveCategoryRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CategoryResponse"];
                };
            };
        };
    };
    ListProductTaxCategories: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TaxCategoriesResponse"];
                };
            };
        };
    };
    ListPriceLists: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PriceListsResponse"];
                };
            };
        };
    };
    CreatePriceList: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreatePriceListRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CatalogPriceListResponse"];
                };
            };
        };
    };
    UpdatePriceList: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                priceListId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdatePriceListRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CatalogPriceListResponse"];
                };
            };
        };
    };
    ListPrices: {
        parameters: {
            query?: {
                priceListId?: string;
                productId?: string;
                on?: string;
                search?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPriceRowResponse"];
                };
            };
        };
    };
    RegisterPrice: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RegisterPriceRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PriceResponse"];
                };
            };
        };
    };
    ResolvePrice: {
        parameters: {
            query: {
                productId: string;
                unit: string;
                quantity: number | string;
                currency: string;
                date: string;
                partyId?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ResolvedPriceResponse"];
                };
            };
        };
    };
    EndPrice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                priceId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["EndPriceRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PriceResponse"];
                };
            };
        };
    };
    VoidPrice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                priceId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListProducts: {
        parameters: {
            query?: {
                search?: string;
                categoryId?: string;
                type?: string;
                isActive?: boolean;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfProductListItemResponse"];
                };
            };
        };
    };
    CreateProduct: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateProductRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductResponse"];
                };
            };
        };
    };
    FindProductByBarcode: {
        parameters: {
            query: {
                code: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BarcodeMatchResponse"];
                };
            };
        };
    };
    GetProduct: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductDetailResponse"];
                };
            };
        };
    };
    UpdateProduct: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateProductRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductResponse"];
                };
            };
        };
    };
    SaveProductUnit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
                unit: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveProductUnitRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductUnitResponse"];
                };
            };
        };
    };
    AddProductBarcode: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AddBarcodeRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BarcodeResponse"];
                };
            };
        };
    };
    RemoveProductBarcode: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
                barcodeId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CreateProductVariant: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveVariantRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductResponse"];
                };
            };
        };
    };
    UpdateProductVariant: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
                variantId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveVariantRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductResponse"];
                };
            };
        };
    };
    SaveKitComponent: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
                componentId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveKitComponentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["KitComponentResponse"];
                };
            };
        };
    };
    RemoveKitComponent: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                productId: string;
                componentId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListCurrencies: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CurrencyListResponse"];
                };
            };
        };
    };
    SaveCurrency: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveCurrencyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CurrencyResponse"];
                };
            };
        };
    };
    ListRateTypes: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RateTypeListResponse"];
                };
            };
        };
    };
    SaveRateType: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveRateTypeRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RateTypeResponse"];
                };
            };
        };
    };
    ConvertCurrency: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ConvertRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ConversionResponse"];
                };
            };
        };
    };
    ListExchangeRates: {
        parameters: {
            query?: {
                From?: string;
                To?: string;
                RateType?: string;
                DateFrom?: string;
                DateTo?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfExchangeRateResponse"];
                };
            };
        };
    };
    RegisterExchangeRate: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RegisterRateRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExchangeRateResponse"];
                };
            };
        };
    };
    ImportExchangeRates: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ImportRatesRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportRatesResponse"];
                };
            };
        };
    };
    GetExchangeRateHistory: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                rateId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExchangeRateHistoryResponse"];
                };
            };
        };
    };
    ListExchangeRateDocuments: {
        parameters: {
            query?: {
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path: {
                rateId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfRateDocument"];
                };
            };
        };
    };
    CorrectExchangeRate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                rateId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CorrectRateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExchangeRateResponse"];
                };
            };
        };
    };
    AnnulExchangeRate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                rateId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AnnulRateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExchangeRateResponse"];
                };
            };
        };
    };
    ListUsers: {
        parameters: {
            query?: {
                search?: string;
                status?: string;
                sort?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfUserResponse"];
                };
            };
        };
    };
    InviteUser: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["InviteUserRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    GetUser: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    BlockUser: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    ActivateUser: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    ResendUserInvitation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    ListUserSessions: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SessionListResponse"];
                };
            };
        };
    };
    RevokeUserSessions: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    RevokeUserSession: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
                sessionId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    GetSecurityPolicy: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SecurityPolicyResponse"];
                };
            };
        };
    };
    UpdateSecurityPolicy: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateSecurityPolicyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SecurityPolicyResponse"];
                };
            };
        };
    };
    UpdateMyProfile: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateProfileRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserResponse"];
                };
            };
        };
    };
    ListMySessions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SessionListResponse"];
                };
            };
        };
    };
    RevokeMyOtherSessions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    RevokeMySession: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                sessionId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListRoles: {
        parameters: {
            query?: {
                search?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfRoleSummaryResponse"];
                };
            };
        };
    };
    CreateRole: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateRoleRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RoleResponse"];
                };
            };
        };
    };
    ListPredefinedRoles: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PredefinedRolesResponse"];
                };
            };
        };
    };
    GetRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                roleId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RoleResponse"];
                };
            };
        };
    };
    UpdateRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                roleId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateRoleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RoleResponse"];
                };
            };
        };
    };
    DeleteRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                roleId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListUserRoles: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserRoleListResponse"];
                };
            };
        };
    };
    AssignUserRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AssignRoleRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UserRoleResponse"];
                };
            };
        };
    };
    UnassignUserRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                userId: string;
                assignmentId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListSegregationRules: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SegregationRulesResponse"];
                };
            };
        };
    };
    UpdateSegregationRule: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                resourceType: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateSegregationRuleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SegregationRuleResponse"];
                };
            };
        };
    };
    ListStock: {
        parameters: {
            query?: {
                productId?: string;
                warehouseId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfStockBalanceResponse"];
                };
            };
        };
    };
    GetStockAvailability: {
        parameters: {
            query: {
                productId: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["StockAvailabilityResponse"];
                };
            };
        };
    };
    GetKardex: {
        parameters: {
            query: {
                productId: string;
                warehouseId: string;
                from: string;
                to: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["KardexResponse"];
                };
            };
        };
    };
    ListProductCosts: {
        parameters: {
            query: {
                productId: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductCostResponse"][];
                };
            };
        };
    };
    ListInventoryAlerts: {
        parameters: {
            query?: {
                includeAcknowledged?: boolean;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfInventoryAlertResponse"];
                };
            };
        };
    };
    AcknowledgeInventoryAlert: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                alertId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["InventoryAlertResponse"];
                };
            };
        };
    };
    ListAdjustments: {
        parameters: {
            query?: {
                branchId?: string;
                warehouseId?: string;
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfAdjustmentResponse"];
                };
            };
        };
    };
    CreateAdjustment: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateAdjustmentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AdjustmentResponse"];
                };
            };
        };
    };
    GetAdjustment: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                adjustmentId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AdjustmentResponse"];
                };
            };
        };
    };
    ApproveAdjustment: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                adjustmentId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReviewAdjustmentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AdjustmentResponse"];
                };
            };
        };
    };
    RejectAdjustment: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                adjustmentId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReviewAdjustmentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AdjustmentResponse"];
                };
            };
        };
    };
    ListCounts: {
        parameters: {
            query?: {
                warehouseId?: string;
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCountResponse"];
                };
            };
        };
    };
    CreateCount: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateCountRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    GetCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    CaptureCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CaptureCountRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountCaptureResponse"];
                };
            };
        };
    };
    ReconcileCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReconcileCountRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    ReopenCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    CancelCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    AdjustCount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                countId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CountResponse"];
                };
            };
        };
    };
    ListTransfers: {
        parameters: {
            query?: {
                warehouseId?: string;
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfTransferResponse"];
                };
            };
        };
    };
    DispatchTransfer: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DispatchTransferRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TransferResponse"];
                };
            };
        };
    };
    GetTransfer: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                transferId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TransferResponse"];
                };
            };
        };
    };
    ReceiveTransfer: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                transferId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReceiveTransferRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TransferResponse"];
                };
            };
        };
    };
    CloseTransfer: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                transferId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CloseTransferRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TransferResponse"];
                };
            };
        };
    };
    ListInventoryPeriods: {
        parameters: {
            query: {
                companyId: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PeriodResponse"][];
                };
            };
        };
    };
    CloseInventoryPeriod: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ClosePeriodRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PeriodResponse"];
                };
            };
        };
    };
    ReopenInventoryPeriod: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReopenPeriodRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PeriodResponse"];
                };
            };
        };
    };
    ListStockLevels: {
        parameters: {
            query?: {
                productId?: string;
                warehouseId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfStockLevelResponse"];
                };
            };
        };
    };
    SaveStockLevel: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveStockLevelRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["StockLevelResponse"];
                };
            };
        };
    };
    DeleteStockLevel: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                stockLevelId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListFiscalConnections: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CompanyFiscalConnectionsResponse"];
                };
            };
        };
    };
    CreateFiscalConnection: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateFiscalConnectionRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalConnectionResponse"];
                };
            };
        };
    };
    UpdateFiscalConnection: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateFiscalConnectionRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalConnectionResponse"];
                };
            };
        };
    };
    TestFiscalConnection: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NoBody"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalConnectionResponse"];
                };
            };
        };
    };
    ActivateFiscalConnection: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NoBody"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalConnectionResponse"];
                };
            };
        };
    };
    CloseFiscalConnection: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NoBody"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalConnectionResponse"];
                };
            };
        };
    };
    ListFiscalDocuments: {
        parameters: {
            query?: {
                companyId?: string;
                branchId?: string;
                documentId?: string;
                documentType?: string;
                number?: string;
                status?: string;
                provider?: string;
                environment?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfFiscalDocumentResponse"];
                };
            };
        };
    };
    ListFiscalDocumentProviders: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalFieldOptionResponse"][];
                };
            };
        };
    };
    GetFiscalDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalDocumentDetailResponse"];
                };
            };
        };
    };
    DownloadFiscalDocumentContent: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    DownloadFiscalDocumentReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    DownloadFiscalDocumentPdf: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ResendFiscalDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NoBody"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalDocumentDetailResponse"];
                };
            };
        };
    };
    DeliverFiscalDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["NoBody"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalDocumentDetailResponse"];
                };
            };
        };
    };
    GetFiscalCalendar: {
        parameters: {
            query?: {
                from?: string;
                to?: string;
            };
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalCalendarResponse"];
                };
            };
        };
    };
    ListLegalReports: {
        parameters: {
            query: {
                year: number | string;
            };
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LegalReportResponse"][];
                };
            };
        };
    };
    DownloadLegalReport: {
        parameters: {
            query?: {
                year?: number | string;
                from?: string;
                to?: string;
                format?: string;
            };
            header?: never;
            path: {
                companyId: string;
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    GetOrganizationContext: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["OrganizationContextResponse"];
                };
            };
        };
    };
    GetOrganizationOptions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["OrganizationOptionsResponse"];
                };
            };
        };
    };
    ListCompanies: {
        parameters: {
            query?: {
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCompanyResponse"];
                };
            };
        };
    };
    CreateCompany: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveCompanyRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CompanyResponse"];
                };
            };
        };
    };
    UpdateCompany: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveCompanyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CompanyResponse"];
                };
            };
        };
    };
    ListBranches: {
        parameters: {
            query?: {
                companyId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfBranchResponse"];
                };
            };
        };
    };
    CreateBranch: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateBranchRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BranchResponse"];
                };
            };
        };
    };
    UpdateBranch: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                branchId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateBranchRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BranchResponse"];
                };
            };
        };
    };
    ListWarehouses: {
        parameters: {
            query?: {
                branchId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfWarehouseResponse"];
                };
            };
        };
    };
    CreateWarehouse: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateWarehouseRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WarehouseResponse"];
                };
            };
        };
    };
    UpdateWarehouse: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                warehouseId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateWarehouseRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WarehouseResponse"];
                };
            };
        };
    };
    ListLocations: {
        parameters: {
            query?: {
                parentId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path: {
                warehouseId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfLocationResponse"];
                };
            };
        };
    };
    CreateLocation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                warehouseId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateLocationRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LocationResponse"];
                };
            };
        };
    };
    UpdateLocation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                locationId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateLocationRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListNumberingSeries: {
        parameters: {
            query?: {
                branchId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfNumberingSeriesResponse"];
                };
            };
        };
    };
    CreateNumberingSeries: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveNumberingSeriesRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["NumberingSeriesResponse"];
                };
            };
        };
    };
    ListNumberingAlerts: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["NumberingAlertsResponse"];
                };
            };
        };
    };
    UpdateNumberingSeries: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                seriesId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveNumberingSeriesRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["NumberingSeriesResponse"];
                };
            };
        };
    };
    GetPartyOptions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyOptionsResponse"];
                };
            };
        };
    };
    ListParties: {
        parameters: {
            query?: {
                search?: string;
                role?: string;
                isActive?: boolean;
                companyId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPartyListItemResponse"];
                };
            };
        };
    };
    CreateParty: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreatePartyRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyResponse"];
                };
            };
        };
    };
    GetParty: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyDetailResponse"];
                };
            };
        };
    };
    UpdateParty: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdatePartyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyResponse"];
                };
            };
        };
    };
    SavePartyRole: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
                role: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SavePartyRoleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyRoleResponse"];
                };
            };
        };
    };
    CreatePartyContact: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SavePartyContactRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyContactResponse"];
                };
            };
        };
    };
    UpdatePartyContact: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
                contactId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SavePartyContactRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyContactResponse"];
                };
            };
        };
    };
    CreatePartyAddress: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SavePartyAddressRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyAddressResponse"];
                };
            };
        };
    };
    UpdatePartyAddress: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
                addressId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SavePartyAddressRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyAddressResponse"];
                };
            };
        };
    };
    ListPartyTaxAttributes: {
        parameters: {
            query?: {
                on?: string;
            };
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyTaxAttributesResponse"];
                };
            };
        };
    };
    RegisterPartyTaxAttribute: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RegisterTaxAttributeRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyTaxAttributeResponse"];
                };
            };
        };
    };
    EndPartyTaxAttribute: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
                attributeId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["EndTaxAttributeRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PartyTaxAttributeResponse"];
                };
            };
        };
    };
    VoidPartyTaxAttribute: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
                attributeId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CreateTestTenant: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateTestTenantRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    GetPlanCatalog: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PlanCatalogResponse"];
                };
            };
        };
    };
    ListTenants: {
        parameters: {
            query?: {
                search?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfTenantSummaryResponse"];
                };
            };
        };
    };
    GetTenant: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TenantDetailResponse"];
                };
            };
        };
    };
    GetTenantUsage: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TenantUsageResponse"];
                };
            };
        };
    };
    ChangeTenantPlan: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ChangePlanRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    AddTenantAddOn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AddTenantAddOnRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    EndTenantAddOn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
                itemId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    AddEntitlementException: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["AddEntitlementExceptionRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    EndEntitlementException: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
                itemId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListTenantFlags: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["TenantFlagListResponse"];
                };
            };
        };
    };
    SetTenantFlag: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                tenantId: string;
                flag: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetTenantFlagRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListFeatureFlags: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FeatureFlagListResponse"];
                };
            };
        };
    };
    SetFeatureFlagRollout: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                flag: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetFlagRolloutRequest"];
            };
        };
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListParameters: {
        parameters: {
            query?: {
                companyId?: string;
                branchId?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ParameterListResponse"];
                };
            };
        };
    };
    GetParameterHistory: {
        parameters: {
            query?: {
                companyId?: string;
                branchId?: string;
            };
            header?: never;
            path: {
                key: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ParameterHistoryResponse"];
                };
            };
        };
    };
    SetParameter: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                key: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SetParameterRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ParameterResponse"];
                };
            };
        };
    };
    GetMyMenu: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MenuResponse"];
                };
            };
        };
    };
    GetMyMenuShortcuts: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MenuShortcutsResponse"];
                };
            };
        };
    };
    AddMyMenuFavorite: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    RemoveMyMenuFavorite: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    RecordMyMenuItemOpened: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    GetMenuSettings: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MenuSettingsResponse"];
                };
            };
        };
    };
    SaveMenuSettings: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveMenuRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["MenuSettingsResponse"];
                };
            };
        };
    };
    LookupPurchaseProducts: {
        parameters: {
            query: {
                q: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseProductResponse"][];
                };
            };
        };
    };
    ListPendingReceipts: {
        parameters: {
            query?: {
                branchId?: string;
                supplierId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    CreatePurchaseOrderFromRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["OrderFromRequisitionRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ClosePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["OrderTransitionRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    CancelPurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["OrderTransitionRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    RequestPurchaseOrderApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestPurchaseApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseApprovalResponse"];
                };
            };
        };
    };
    GetPurchaseOrderReceivable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SourcePendingResponse"][];
                };
            };
        };
    };
    ScanPurchaseOrderLine: {
        parameters: {
            query: {
                code: string;
            };
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReceiptScanResponse"];
                };
            };
        };
    };
    CreatePurchaseReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReceiptRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    GetPurchaseReceiptInvoiceable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SourcePendingResponse"][];
                };
            };
        };
    };
    GetPurchaseReceiptReturnable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SourcePendingResponse"][];
                };
            };
        };
    };
    CreatePurchaseInvoiceFromReceipts: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["InvoiceFromReceiptsRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    CreatePurchaseSupportDocumentFromReceipts: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SupportDocumentFromReceiptsRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    CreatePurchaseReturn: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseReturnRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    CreatePurchaseCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseCreditNoteRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseRequisitions: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    CreatePurchaseRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    GetPurchaseRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ReplacePurchaseRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplacePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseRequisition: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseOrders: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    CreatePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    GetPurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ReplacePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplacePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseReceipts: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    GetPurchaseReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseInvoices: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    CreatePurchaseInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    GetPurchaseInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ReplacePurchaseInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplacePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseSupportDocuments: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    CreatePurchaseSupportDocument: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    GetPurchaseSupportDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ReplacePurchaseSupportDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplacePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseSupportDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseSupportDocument: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseReturns: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    GetPurchaseReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseCreditNotes: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseDocumentSummary"];
                };
            };
        };
    };
    GetPurchaseCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    DeletePurchaseCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssuePurchaseCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssuePurchaseDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseDocumentResponse"];
                };
            };
        };
    };
    ListPurchaseApprovals: {
        parameters: {
            query?: {
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPurchaseApprovalResponse"];
                };
            };
        };
    };
    ApprovePurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecidePurchaseApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseApprovalResponse"];
                };
            };
        };
    };
    RejectPurchaseOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecidePurchaseApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PurchaseApprovalResponse"];
                };
            };
        };
    };
    GetWithholdingCertificateOptions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WithholdingCertificateOptions"];
                };
            };
        };
    };
    ListPendingWithholdingCertificates: {
        parameters: {
            query?: {
                branchId?: string;
                supplierId?: string;
                taxCode?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPendingCertificateResponse"];
                };
            };
        };
    };
    ListWithholdingCertificates: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                supplierId?: string;
                taxCode?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCertificateSummary"];
                };
            };
        };
    };
    IssueWithholdingCertificate: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueCertificateRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CertificateResponse"];
                };
            };
        };
    };
    GetWithholdingCertificate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CertificateResponse"];
                };
            };
        };
    };
    DownloadWithholdingCertificatePdf: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    VoidWithholdingCertificate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidCertificateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CertificateResponse"];
                };
            };
        };
    };
    ListReceivableItems: {
        parameters: {
            query?: {
                partyId?: string;
                companyId?: string;
                branchId?: string;
                documentId?: string[];
                open?: boolean;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfOpenItemResponse"];
                };
            };
        };
    };
    GetReceivableItem: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["OpenItemDetailResponse"];
                };
            };
        };
    };
    GetReceivablePartyBalances: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BalanceResponse"][];
                };
            };
        };
    };
    GetReceivableAging: {
        parameters: {
            query?: {
                companyId?: string;
                partyId?: string;
                asOf?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AgingResponse"][];
                };
            };
        };
    };
    ApplyReceivableCredit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ApplyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": string[];
                };
            };
        };
    };
    ReverseReceivableAllocation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReverseAllocationRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": string;
                };
            };
        };
    };
    ListPayableItems: {
        parameters: {
            query?: {
                partyId?: string;
                companyId?: string;
                branchId?: string;
                documentId?: string[];
                open?: boolean;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfOpenItemResponse"];
                };
            };
        };
    };
    GetPayableItem: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["OpenItemDetailResponse"];
                };
            };
        };
    };
    GetPayablePartyBalances: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                partyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["BalanceResponse"][];
                };
            };
        };
    };
    GetPayableAging: {
        parameters: {
            query?: {
                companyId?: string;
                partyId?: string;
                asOf?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["AgingResponse"][];
                };
            };
        };
    };
    ApplyPayableCredit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ApplyRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": string[];
                };
            };
        };
    };
    ReversePayableAllocation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReverseAllocationRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": string;
                };
            };
        };
    };
    ListReceipts: {
        parameters: {
            query?: {
                partyId?: string;
                branchId?: string;
                cashSessionId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPaymentSummaryResponse"];
                };
            };
        };
    };
    CreateReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PaymentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PaymentResponse"];
                };
            };
        };
    };
    GetReceipt: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PaymentResponse"];
                };
            };
        };
    };
    ListDisbursements: {
        parameters: {
            query?: {
                partyId?: string;
                branchId?: string;
                cashSessionId?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfPaymentSummaryResponse"];
                };
            };
        };
    };
    CreateDisbursement: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PaymentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PaymentResponse"];
                };
            };
        };
    };
    GetDisbursement: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PaymentResponse"];
                };
            };
        };
    };
    ConvertReceiptAmount: {
        parameters: {
            query: {
                branchId: string;
                from: string;
                to: string;
                amount: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReceiptConversionResponse"];
                };
            };
        };
    };
    RunRevaluation: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RevaluationRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RevaluationRunResponse"];
                };
            };
        };
    };
    GetRevaluation: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RevaluationResponse"];
                };
            };
        };
    };
    ExportAccountingMovements: {
        parameters: {
            query: {
                companyId: string;
                from: string;
                to: string;
                layout?: string;
                allowUnmapped?: boolean;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListAccountingExportLayouts: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExportLayoutResponse"][];
                };
            };
        };
    };
    SaveAccountingExportLayout: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ExportLayoutRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExportLayoutResponse"];
                };
            };
        };
    };
    GetReceivedWithholdingOptions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WithholdingCertificateOptions"];
                };
            };
        };
    };
    ListReceivedWithholdings: {
        parameters: {
            query?: {
                branchId?: string;
                partyId?: string;
                taxCode?: string;
                voided?: boolean;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfWithholdingSummaryResponse"];
                };
            };
        };
    };
    RegisterReceivedWithholding: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RegisterWithholdingRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WithholdingResponse"];
                };
            };
        };
    };
    GetReceivedWithholding: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WithholdingResponse"];
                };
            };
        };
    };
    VoidReceivedWithholding: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidWithholdingRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["WithholdingResponse"];
                };
            };
        };
    };
    ListCashRegisters: {
        parameters: {
            query?: {
                branchId?: string;
                active?: boolean;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCashRegisterResponse"];
                };
            };
        };
    };
    CreateCashRegister: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateCashRegisterRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashRegisterResponse"];
                };
            };
        };
    };
    UpdateCashRegister: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["UpdateCashRegisterRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashRegisterResponse"];
                };
            };
        };
    };
    ListCashSessions: {
        parameters: {
            query?: {
                branchId?: string;
                registerId?: string;
                cashierId?: string;
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCashSessionSummaryResponse"];
                };
            };
        };
    };
    OpenCashSession: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["OpenCashSessionRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
        };
    };
    GetCashSession: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
        };
    };
    GetCurrentCashSession: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CreateCashMovement: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CashMovementRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
        };
    };
    CloseCashSession: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CloseCashSessionRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
        };
    };
    ReviewCashSession: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReviewCashSessionRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CashSessionResponse"];
                };
            };
        };
    };
    GetDashboard: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["DashboardResponse"];
                };
            };
        };
    };
    GetSalesReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                from?: string;
                to?: string;
                groupBy?: string;
                salespersonId?: string;
                customerId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfSalesReportRowAndSalesReportTotals"];
                };
            };
        };
    };
    GetCommissionsReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                from?: string;
                to?: string;
                salespersonId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfCommissionReportRowAndCommissionReportTotals"];
                };
            };
        };
    };
    GetCommissionMovementsReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                from?: string;
                to?: string;
                salespersonId?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfCommissionMovementReportRowAndCommissionMovementReportTotals"];
                };
            };
        };
    };
    GetReceivablesAgingReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                partyId?: string;
                asOf?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfAgingReportRowAndAgingReportTotals"];
                };
            };
        };
    };
    GetPayablesAgingReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                partyId?: string;
                asOf?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfAgingReportRowAndAgingReportTotals"];
                };
            };
        };
    };
    GetStockValuationReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                warehouseId?: string;
                asOf?: string;
                groupBy?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfStockValuationRowAndStockValuationTotals"];
                };
            };
        };
    };
    GetStockMovementsReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                warehouseId?: string;
                from?: string;
                to?: string;
                kind?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfStockMovementsRowAndStockMovementsTotals"];
                };
            };
        };
    };
    GetStockTurnoverReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                warehouseId?: string;
                from?: string;
                to?: string;
                order?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReportResponseOfStockTurnoverRowAndStockTurnoverTotals"];
                };
            };
        };
    };
    GetReplenishmentReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                warehouseId?: string;
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ReplenishmentReportResponse"];
                };
            };
        };
    };
    GetFiscalDocumentsReport: {
        parameters: {
            query: {
                companyId: string;
                branchId?: string;
                from?: string;
                to?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["FiscalStatusReportResponse"];
                };
            };
        };
    };
    ListRuleSets: {
        parameters: {
            query?: {
                search?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfRuleSetSummaryResponse"];
                };
            };
        };
    };
    CreateRuleSet: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateRuleSetRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    ListRuleSetVersions: {
        parameters: {
            query?: {
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfRuleSetVersionSummaryResponse"];
                };
            };
        };
    };
    CreateRuleSetDraft: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                code: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    GetRuleSetVersion: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    RenameRuleSet: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RenameRuleSetRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    DiscardRuleSetDraft: {
        parameters: {
            query: {
                rowVersion: number | string;
            };
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    AddRule: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveRuleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    UpdateRule: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
                ruleId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveRuleRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    RemoveRule: {
        parameters: {
            query: {
                rowVersion: number | string;
            };
            header?: never;
            path: {
                versionId: string;
                ruleId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    SimulateRuleSet: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SimulateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SimulationResponse"];
                };
            };
        };
    };
    PublishRuleSet: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                versionId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["PublishRuleSetRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["RuleSetVersionResponse"];
                };
            };
        };
    };
    ListValueUnits: {
        parameters: {
            query?: {
                search?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfValueUnitResponse"];
                };
            };
        };
    };
    CreateValueUnit: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateValueUnitRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ValueUnitResponse"];
                };
            };
        };
    };
    ChangeValueUnit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                unitId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ChangeValueUnitRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ValueUnitResponse"];
                };
            };
        };
    };
    RemoveValueUnit: {
        parameters: {
            query: {
                rowVersion: number | string;
            };
            header?: never;
            path: {
                unitId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListQuotes: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    CreateQuote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetQuote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    ReplaceQuote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplaceSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteQuote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CalculateQuote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    IssueQuote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestQuoteApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListOrders: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    CreateOrder: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    ReplaceOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplaceSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CalculateOrder: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    IssueOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestOrderApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListInvoices: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    CreateInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    ReplaceInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplaceSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CalculateInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    IssueInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestInvoiceApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListPosTickets: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    CreatePosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetPosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    ReplacePosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReplaceSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeletePosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    CalculatePosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    IssuePosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestPosTicketApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListCreditNotes: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    GetCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssueCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestCreditNoteApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListDebitNotes: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    GetDebitNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteDebitNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssueDebitNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestDebitNoteApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListReturns: {
        parameters: {
            query?: {
                status?: string;
                branchId?: string;
                partyId?: string;
                number?: string;
                from?: string;
                to?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfSalesDocumentSummary"];
                };
            };
        };
    };
    GetReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    DeleteReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    IssueReturn: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["IssueSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    RequestReturnApproval: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RequestApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    VoidInvoice: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    VoidPosTicket: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    VoidCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    VoidDebitNote: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["VoidSalesDocumentRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    CreateCreditNote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreditNoteRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    CreateDebitNote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DebitNoteRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    CreateReturn: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ReturnRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetInvoiceReturnable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LinkedLineResponse"][];
                };
            };
        };
    };
    GetPosTicketReturnable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LinkedLineResponse"][];
                };
            };
        };
    };
    GetCreditNoteReceivable: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["LinkedLineResponse"][];
                };
            };
        };
    };
    CreateOrderFromQuote: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ConvertQuoteRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    CancelOrder: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CancelOrderRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    GetOrderPending: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["PendingLineResponse"][];
                };
            };
        };
    };
    CreateInvoiceFromOrder: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["InvoiceOrderRequest"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["SalesDocumentResponse"];
                };
            };
        };
    };
    LookupSalesProducts: {
        parameters: {
            query: {
                q: string;
                branchId: string;
                partyId?: string;
                warehouseId?: string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ProductLookupResponse"][];
                };
            };
        };
    };
    ListCommissionRates: {
        parameters: {
            query?: {
                salespersonId?: string;
                endsFrom?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfCommissionRateResponse"];
                };
            };
        };
    };
    RegisterCommissionRate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["RegisterCommissionRateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CommissionRateResponse"];
                };
            };
        };
    };
    EndCommissionRate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                rateId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["EndCommissionRateRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CommissionRateResponse"];
                };
            };
        };
    };
    VoidCommissionRate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                companyId: string;
                rateId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListDiscountApprovals: {
        parameters: {
            query?: {
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfApprovalResponse"];
                };
            };
        };
    };
    ApproveDiscount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecideApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    RejectDiscount: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecideApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListCreditApprovals: {
        parameters: {
            query?: {
                status?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfApprovalResponse"];
                };
            };
        };
    };
    ApproveCredit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecideApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    RejectCredit: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                id: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["DecideApprovalRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ApprovalResponse"];
                };
            };
        };
    };
    ListImportDefinitions: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportDefinitionResponse"][];
                };
            };
        };
    };
    GetImportTemplate: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                definition: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListImportMappings: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                definition: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportMappingResponse"][];
                };
            };
        };
    };
    UploadImportFile: {
        parameters: {
            query: {
                FileName: string;
            };
            header?: never;
            path: {
                definition: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/octet-stream": components["schemas"]["Stream"];
                "text/csv": components["schemas"]["Stream"];
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet": components["schemas"]["Stream"];
            };
        };
        responses: {
            /** @description Created */
            201: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["UploadImportResponse"];
                };
            };
        };
    };
    SaveImportMapping: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["SaveImportMappingRequest"];
            };
        };
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportMappingResponse"];
                };
            };
        };
    };
    DeleteImportMapping: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                mappingId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description No Content */
            204: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListImports: {
        parameters: {
            query?: {
                definition?: string;
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfImportJobResponse"];
                };
            };
        };
    };
    GetImport: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportJobResponse"];
                };
            };
        };
    };
    ValidateImport: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ValidateImportRequest"];
            };
        };
        responses: {
            /** @description Accepted */
            202: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportJobResponse"];
                };
            };
        };
    };
    ConfirmImport: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["ConfirmImportRequest"];
            };
        };
        responses: {
            /** @description Accepted */
            202: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportJobResponse"];
                };
            };
        };
    };
    CancelImport: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ImportJobResponse"];
                };
            };
        };
    };
    ListImportErrors: {
        parameters: {
            query?: {
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfImportRowErrorResponse"];
                };
            };
        };
    };
    GetImportErrorReport: {
        parameters: {
            query?: {
                format?: string;
            };
            header?: never;
            path: {
                jobId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
    ListExportLists: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExportListResponse"][];
                };
            };
        };
    };
    ListExports: {
        parameters: {
            query?: {
                Cursor?: string;
                Limit?: number | string;
            };
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["CursorPageOfExportJobResponse"];
                };
            };
        };
    };
    CreateExport: {
        parameters: {
            query?: never;
            header?: never;
            path?: never;
            cookie?: never;
        };
        requestBody: {
            content: {
                "application/json": components["schemas"]["CreateExportRequest"];
            };
        };
        responses: {
            /** @description Accepted */
            202: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExportJobResponse"];
                };
            };
        };
    };
    GetExport: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                exportId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content: {
                    "application/json": components["schemas"]["ExportJobResponse"];
                };
            };
        };
    };
    GetExportFile: {
        parameters: {
            query?: never;
            header?: never;
            path: {
                exportId: string;
            };
            cookie?: never;
        };
        requestBody?: never;
        responses: {
            /** @description OK */
            200: {
                headers: {
                    [name: string]: unknown;
                };
                content?: never;
            };
        };
    };
}
