namespace LegacyShop.Constants
{
    public static class OrderStatuses
    {
        public const string New = "NEW";
        public const string Pending = "PENDING";
        public const string Review = "REVIEW";
        public const string Cancelled = "CANCELLED";
    }

    public static class CustomerTiers
    {
        public const string Gold = "GOLD";
        public const string Silver = "SILVER";
        public const string Bronze = "BRONZE";
    }

    public static class OrderRules
    {
        public const int MaxItemsPerOrder = 50;
        public const int MaxQuantityPerItem = 100;
        public const int MaxOpenOrders = 5;

        public const decimal GoldTierDiscount = 0.10m;
        public const decimal SilverTierDiscount = 0.05m;
        public const decimal BronzeTierDiscount = 0.02m;

        public const int LargeQuantityThreshold = 10;
        public const decimal LargeQuantityDiscount = 0.07m;
        public const int MediumQuantityThreshold = 5;
        public const decimal MediumQuantityDiscount = 0.03m;

        public const string PercentOffCouponCode = "SAVE10";
        public const decimal PercentOffCouponRate = 0.10m;
        public const string MinimumSpendCouponCode = "SAVE20";
        public const decimal MinimumSpendCouponRate = 0.20m;
        public const decimal MinimumSpendCouponThreshold = 200m;
        public const string FlatCouponCode = "FREESHIP";
        public const decimal FlatCouponDiscount = 15m;
        public const string StoredCouponAuditPrefix = "COUPON:";
        public const decimal StoredCouponDiscount = 5m;

        public const decimal TaxRate = 0.18m;
        public const decimal LowShippingThreshold = 50m;
        public const decimal LowShippingCharge = 4.99m;
        public const decimal MidShippingThreshold = 100m;
        public const decimal MidShippingCharge = 2.49m;

        public const decimal GoldCreditLimitMultiplier = 2m;
        public const decimal ReviewThreshold = 1000m;
        public const decimal BronzeUpgradeThreshold = 500m;
        public const decimal SilverUpgradeThreshold = 800m;
    }
}
