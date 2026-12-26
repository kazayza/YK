namespace YKCoatings.Helpers
{
    public static class ModuleRouteHelper
    {
        public static string GetRoute(string moduleCode)
        {
            return moduleCode?.ToUpper() switch
            {
                // البيانات الأساسية
                "SCR_ITEMS"      => "/items",
                "SCR_CATEGORIES" => "/categories",
                "SCR_UNITS"      => "/units",
                "SCR_CURRENCIES"=> "/currencies",
                "SCR_PAYTERMS"=> "/payment-terms",
                "SCR_WAREHOUSES" => "/warehouses",
                "SCR_SUPPLIERS"  => "/suppliers",
                "SCR_CUSTOMERS"  => "/customers",
                "SCR_PRICELISTS" => "/pricelists",
                "SCR_SETTINGS"   => "/settings",

                // المشتريات
                "SCR_PR"   => "/purchase-requests",
                "SCR_PO"   => "/purchase-orders",
                "SCR_GRN"  => "/goods-receipt",
                "SCR_PINV" => "/purchase-invoices",
                "SCR_PRET" => "/purchase-returns",

                // التصنيع
                "SCR_MFG_DASHBOARD" => "/manufacturing-dashboard",
                "SCR_BOM"     => "/boms",
                "SCR_PRODORD" => "/production-orders",
                "SCR_MATISS"  => "/material-issues",
                "SCR_BATCH"   => "/production-batches",
                "SCR_QC"      => "/module/SCR_QC",
                //"SCR_CONTRACT" => "/contract-orders",

                // المخازن
                "SCR_STOCK"    => "/stock",
                "SCR_TRANS"    => "/stock-movements",
                "SCR_TRANSFER" => "/stock-transfer",
                "SCR_COUNT"    => "/stock-count",

                // المبيعات
                "SCR_QUOT" => "/quotations",
                "SCR_SO"   => "/sales-orders",
                "SCR_SINV" => "/sales-invoices",
                "SCR_SRET" => "/sales-returns",

                // الخزينة -   
                "SCR_CASHBOX"    => "/cash-boxes",
                "SCR_CASHBOXES"  => "/cash-boxes",
                "SCR_BANKS"      => "/cash-boxes",
                "SCR_BANKACC"    => "/bank-accounts",
                "SCR_BANK_ACCOUNTS" => "/bank-accounts",
                "SCR_CASHTRANS"  => "/cash-transfers",
                "SCR_CASHSTAT"   => "/cash-box-statement",
                "SCR_DAILYCLOSE" => "/module/SCR_DAILYCLOSE",
                "SCR_TREASURY"   => "/treasury-dashboard",

                // الحسابات -    Pro
                "SCR_COA"      => "/chart-of-accounts",
                "SCR_JV"       => "/journal-entries",
                "SCR_JV_NEW"   => "/journal-entries/new",
                "SCR_RECV"     => "/accounting-vouchers?type=receipt",
                "SCR_PAYV"     => "/accounting-vouchers?type=payment",
                "SCR_EXPENSES" => "/expenses",
                "SCR_EXPENSE"  => "/expenses",
                "SCR_OVERHEAD" => "/expenses",
                "SCR_OVERHEAD_EXPENSES" => "/expenses",
                "SCR_CHEQUES"  => "/cheques",
                "SCR_CHEQUE"   => "/cheques",
                "SCR_COST"     => "/cost-centers",
                "SCR_COSTCENTERS" => "/cost-centers",
                "SCR_COST_CENTERS" => "/cost-centers",
                "SCR_FY"       => "/fiscal-years",
                "SCR_FISCALYEARS" => "/fiscal-years",
                "SCR_FISCAL_YEARS" => "/fiscal-years",
                "SCR_TRIAL"    => "/trial-balance",
                "SCR_TRIALBAL" => "/trial-balance",
                "SCR_TB"       => "/trial-balance",
                "SCR_INCOME"   => "/income-statement",
                "SCR_INCOMESTMT" => "/income-statement",
                "SCR_INCOME_STATEMENT" => "/income-statement",
                "SCR_BS"       => "/balance-sheet",
                "SCR_BALANCESHEET" => "/balance-sheet",
                "SCR_BALANCE_SHEET" => "/balance-sheet",
                "SCR_LEDGER"   => "/account-ledger",
                "SCR_ACCLEDGER"=> "/account-ledger",
                "SCR_ACCOUNT_LEDGER" => "/account-ledger",
                "SCR_COSTCARD" => "/cost-card",

                // الموارد البشرية
                "SCR_DEPARTMENTS"    => "/departments",
                "SCR_JOBTITLES"=> "/jobtitles",
                "SCR_EMP"     => "/employees",
                "SCR_ATTEND"  => "/attendance",
                "SCR_LEAVE"   => "/leaves",
                "SCR_PAYROLL" => "/payroll",
                "SCR_LOANS"   => "/loans",
                "SCR_PENALTY" => "/penalties",
                "SCR_HOLIDAYS"=> "/holidays",
                "SCR_LV_BALANCE"=> "/leave-balances",
                "SCR_LV_TYPE"=> "/leavetypes",

                // إدارة النظام
                "SCR_USERS"    => "/users",
                "SCR_ROLES"    => "/roles",
                "SCR_AUDIT"    => "/audit-log",
                "SCR_LOGINLOG" => "/login-history",
                "SCR_AI_LOG"   => "/ai/question-log",
                //"SCR_BACKUP"   => "/backup",
                //"SCR_SYSSET"   => "/system-settings",

                // التقارير
                "SCR_RPT" => "/reports",
                "SCR_RPT_SALES_CUST" => "/reports/sales-by-customer",
                "SCR_RPT_SALES_ITEM" => "/reports/sales-by-item",
                "SCR_RPT_SALES_REP" => "/reports/sales-by-rep",
                "SCR_RPT_CUST_AGING" => "/reports/customer-aging",
                "SCR_RPT_SALES_RET" => "/reports/sales-returns",
                "SCR_RPT_SALES_OPEN" => "/reports/sales-open",
                "SCR_RPT_PENDING_DELIVERY" => "/reports/pending-deliveries",
                "SCR_RPT_PUR_SUP" => "/reports/purchases-by-supplier",
                "SCR_RPT_PUR_ITEM" => "/reports/purchases-by-item",
                "SCR_RPT_SUP_AGING" => "/reports/supplier-aging",
                "SCR_RPT_PO_OPEN" => "/reports/purchase-open",
                "SCR_RPT_PR_OPEN" => "/reports/purchase-requests-open",
                "SCR_RPT_REORDER" => "/reports/reorder",
                "SCR_RPT_SLOW" => "/reports/slow-moving",
                "SCR_RPT_EXPIRY" => "/reports/near-expiry",
                "SCR_RPT_COUNT_VAR" => "/reports/count-variance",
                "SCR_RPT_PROD_ORDERS" => "/reports/production-orders",
                "SCR_RPT_CONSUMPTION_VAR" => "/reports/consumption-variance",
                "SCR_RPT_BATCH_COST" => "/reports/batch-cost",
                "SCR_RPT_PROD_OUTPUT" => "/reports/production-output",
                "SCR_RPT_MAT_ISSUE" => "/reports/material-issues",
                "SCR_RPT_CUST_STATEMENT" => "/reports/customer-statement",
                "SCR_RPT_SUP_STATEMENT" => "/reports/supplier-statement",
                "SCR_RPT_CUST_BAL" => "/reports/customer-balances",
                "SCR_RPT_SUP_BAL" => "/reports/supplier-balances",
                "SCR_RPT_CASHFLOW" => "/reports/cash-flow",
                "SCR_RPT_CHEQUES" => "/reports/cheques",
                "SCR_RPT_EXPENSES" => "/reports/expenses",
                "SCR_RPT_PAYROLL" => "/reports/payroll-summary",
                "SCR_RPT_LOANS" => "/reports/loans",
                "SCR_RPT_ATTENDANCE" => "/reports/attendance",
                "SCR_RPT_LEAVES" => "/reports/leaves",
                "SCR_RPT_PENALTIES" => "/reports/penalties",
                "SCR_RPT_KPI" => "/reports/kpi",
                "SCR_RPT_EXEC" => "/reports/executive",

                _ => $"/module/{moduleCode}"
            };
        }
    }
}