/*
    Copilot Insights dashboard - schema
    ------------------------------------------------------------------------
    What the web dashboard (dashboard/CopilotInsights) needs on top of the bi
    star schema: who may see what, the settings and reference data its admin
    module edits, an audit log, and two things built by
    dash.usp_RefreshDashboard (Create-CopilotDashboardProcedure.sql):

      dash.Person       one row per person in audit.UserDirectory, with their
                        level below the configured top of the organization
      dash.OrgClosure   every (manager, person under them) pair at any depth,
                        by UPN - the security model's subtree lookup
      dash.UserDay      per person per day they used Copilot: interactions,
                        prompts, sessions, flags - so the pages read a small
                        rollup instead of scanning the facts, for any period
                        of 7 to 365 days

    The security model (enforced by the app, on every query):
      - A person granted Organization (Admin alone is not enough), the top of the organization
        (Setting OrgTopUpn) and anyone reporting directly to them see the
        whole organization.
      - Everyone else sees themselves and everyone under them, at any depth;
        someone with no reports sees only themselves.
      - Named or sensitive detail also needs the page's persona role
        (Adoption, Licensing, Security, Compliance, Agents, Enablement).
    OrgTopUpn is set in the admin module. Until it is, nobody is treated as
    Level 1 or 2 automatically: an account with no manager in AD is as often
    a service account as the CEO.

    Idempotent. Single batch. Requires SQL Server 2017+, and the bi schema
    (Create-CopilotBiSchema.sql) for dash.fnScopeUsers.
*/
SET NOCOUNT ON;

IF SCHEMA_ID(N'dash') IS NULL
    EXEC (N'CREATE SCHEMA dash AUTHORIZATION dbo;');

/* Settings the admin module edits. */
IF OBJECT_ID(N'dash.Setting', N'U') IS NULL
    CREATE TABLE dash.Setting
    (
        Name        VARCHAR(64)     NOT NULL CONSTRAINT PK_DashSetting PRIMARY KEY,
        Value       NVARCHAR(400)   NULL,
        Description NVARCHAR(400)   NULL,
        UpdatedBy   NVARCHAR(256)   NULL,
        UpdatedUtc  DATETIME2(0)    NOT NULL CONSTRAINT DF_DashSetting_Updated DEFAULT (SYSUTCDATETIME())
    );
MERGE dash.Setting AS t
USING (VALUES
    ('OrgTopUpn',    CAST(NULL AS NVARCHAR(400)), N'UPN of the top of the organization (the CEO). They and their direct reports see the whole organization. Empty: taken from the org chart (OrgTopUpnDetected).'),
    ('MinGroupSize', N'10',  N'Breakdowns hide groups with fewer people than this, folding them into "Smaller groups", so a group total cannot reveal one person.'),
    ('DefaultDays',  N'30', N'Days shown when a page opens: 7, 14, 30, 90, 180 or 365.'),
    ('InactiveDays', N'28', N'The one rule for unused and idle: a Copilot license, a GitHub Copilot seat, a premium Power Platform license or a model deployment with no use for this many days counts as unused.'),
    ('HeavyDays', N'6', N'A heavy user used Copilot on this many or more of the last 30 days with data: the upgrade list, Demand for licenses and Renewal sizing.'),
    ('LicenseMonthlyCost', N'30', N'What one Copilot license costs a month, for the license recommendations.'),
    ('LicenseCurrency', N'USD', N'The currency LicenseMonthlyCost is in.'),
    ('MaxViewerLevel', N'0', N'Who can open the dashboard (2.4.4): 0 everyone in the directory; N levels 1 to N below the top, and anyone granted a role other than Admin. Set in Admin > Access.'),
    ('ProtectedLevels', N'5', N'Levels 1 to N of the organization are never on a revoke, reclaim, pay-as-you-go or training list (2.4.6); 0 for none. Set in Admin > Access.'),
    /* The assumptions Leadership > Costs and savings values and prices with. */
    ('FabricReservedDiscount', N'0.41', N'2.6.6: what a one-year reservation takes off a Fabric capacity''s pay-as-you-go price, as a fraction (0.41 is 41%).'),
    ('FlowMinutesPerRun', N'3', N'2.6.6: the minutes one run of a cloud flow saves, where the flow inventory gives none for it.'),
    ('PowerBiCopilotMinutes', N'3', N'2.6.6: the minutes one Copilot in Power BI or Fabric request saves an analyst.'),
    ('CostIdleDays', N'30', N'2.6.6: a GitHub Copilot seat, a premium Power Platform license or a model deployment unused this many days counts as idle. Kept for older dashboards: the dashboard reads InactiveDays now.'),
    /* What Licensing > Credit use estimates Copilot Credits and tokens with. */
    ('CreditsPerAnswer', N'2', N'2.6.6: Copilot Credits a billed agent answer costs (a generative answer).'),
    ('CreditsPerGrounding', N'10', N'2.6.6: Copilot Credits grounding a billed answer in the organization''s data (Microsoft Graph) adds.'),
    ('CreditsPerAction', N'5', N'2.6.6: Copilot Credits an agent action adds; counted where an agent calls another.'),
    ('TokensPerTurn', N'1500', N'2.6.6: the tokens one Copilot turn takes before grounding (instructions, prompt, history), for the rough token estimate.'),
    ('TokensPerResource', N'1000', N'2.6.6: the tokens each file, mail or page read for grounding adds, for the rough token estimate.'),
    ('TokensPerAnswer', N'400', N'2.6.6: the tokens one answer gives back, for the rough token estimate.'),
    ('Agent365MonthlyPrice', N'15', N'3.5.0: Agent 365''s price a user a month, for Licensing > Agent 365 sizing.'),
    ('DisabledGraceDays', N'90', N'3.5.0: a license on a disabled account is reclaimable only this many days after its last Copilot use (0 to 365). Never used, or gone from the directory: at once.')
) AS s (Name, Value, Description)
ON t.Name = s.Name
WHEN NOT MATCHED THEN INSERT (Name, Value, Description) VALUES (s.Name, s.Value, s.Description);

/*
    What a license or unit of capacity costs a month, for Leadership > Costs and savings. A license is
    matched to audit.LicenseSku by its SKU part number (Item); the other items are units the page prices: a GB of
    Dataverse capacity over the entitlement, a pay-as-you-go Copilot Credit, a capacity pack, a GitHub Copilot
    seat. Seeded with list prices in USD as of 2026; a row an administrator changed is kept on every install.
    A license whose part number is not here is left out of the spend, and the page says how many are.
*/
IF OBJECT_ID(N'dash.CostPrice', N'U') IS NULL
    CREATE TABLE dash.CostPrice
    (
        Item         VARCHAR(64)     NOT NULL CONSTRAINT PK_DashCostPrice PRIMARY KEY,
        Area         NVARCHAR(40)    NOT NULL,   -- Microsoft 365 Copilot | GitHub Copilot | Power Automate | Power Apps | Power BI | Copilot Studio | Dataverse
        Name         NVARCHAR(200)   NOT NULL,
        Unit         NVARCHAR(40)    NOT NULL,   -- user, flow, GB, credit, pack, seat
        MonthlyPrice DECIMAL(19, 4)  NOT NULL,   -- a month, for a license; for a credit, each
        Currency     NVARCHAR(8)     NULL,       -- NULL: LicenseCurrency
        Note         NVARCHAR(400)   NULL,
        UpdatedBy    NVARCHAR(256)   NULL,
        UpdatedUtc   DATETIME2(0)    NOT NULL CONSTRAINT DF_DashCostPrice_Updated DEFAULT (SYSUTCDATETIME())
    );
MERGE dash.CostPrice AS t
USING (VALUES
    ('POWERAUTOMATE_ATTENDED_RPA',   N'Power Automate',  N'Power Automate Premium',             N'user',   15,    N'Premium connectors, desktop flows (attended RPA), process mining.'),
    ('FLOW_PER_USER',                N'Power Automate',  N'Power Automate per user (earlier plan)', N'user', 15,  NULL),
    ('POWERAUTOMATE_UNATTENDED_RPA', N'Power Automate',  N'Power Automate Process',             N'flow',   150,   N'One flow or bot, run unattended, whoever triggers it.'),
    ('FLOW_PER_PROCESS',             N'Power Automate',  N'Power Automate Process (earlier name)', N'flow', 150,  NULL),
    ('POWERAPPS_PER_USER',           N'Power Apps',      N'Power Apps Premium',                 N'user',   20,    NULL),
    ('POWERAPPS_PER_APP_NEW',        N'Power Apps',      N'Power Apps per app',                 N'user',   10,    N'Pay-as-you-go, per active user per app (the $5 per-app plan is no longer sold).'),
    ('PBI_PREMIUM_PER_USER',         N'Power BI',        N'Power BI Premium Per User',          N'user',   24,    NULL),
    ('POWER_BI_PRO',                 N'Power BI',        N'Power BI Pro',                       N'user',   14,    NULL),
    ('COPILOT_STUDIO_PAYG_CREDIT',   N'Copilot Studio',  N'Copilot Credit, pay-as-you-go',      N'credit', 0.01,  N'Billed through an Azure subscription.'),
    ('COPILOT_STUDIO_PACK',          N'Copilot Studio',  N'Copilot Credit capacity pack',       N'pack',   200,   N'25,000 credits a month, prepaid: 0.008 a credit.'),
    ('DATAVERSE_DATABASE_GB',        N'Dataverse',       N'Dataverse database capacity',        N'GB',     40,    N'Each GB over the entitlement.'),
    ('DATAVERSE_FILE_GB',            N'Dataverse',       N'Dataverse file capacity',            N'GB',     2,     N'Each GB over the entitlement.'),
    ('DATAVERSE_LOG_GB',             N'Dataverse',       N'Dataverse log capacity',             N'GB',     10,    N'Each GB over the entitlement.'),
    ('GITHUB_COPILOT_BUSINESS',      N'GitHub Copilot',  N'GitHub Copilot Business',            N'seat',   19,    NULL),
    ('GITHUB_COPILOT_ENTERPRISE',    N'GitHub Copilot',  N'GitHub Copilot Enterprise',          N'seat',   39,    NULL)
) AS s (Item, Area, Name, Unit, MonthlyPrice, Note)
ON t.Item = s.Item
WHEN NOT MATCHED THEN INSERT (Item, Area, Name, Unit, MonthlyPrice, Note, UpdatedBy) VALUES (s.Item, s.Area, s.Name, s.Unit, s.MonthlyPrice, s.Note, N'install');

/*
    A volume price, and the Dataverse capacity a license brings to the tenant.
      TierFromSeats, TierPrice  from this many seats, every seat costs TierPrice (Power Apps Premium: 12 from 2,000).
                                A cut that takes the count under it puts every seat back on MonthlyPrice, so Costs and
                                savings counts what a cut really saves.
      DatabaseGbPerSeat, FileGbPerSeat  the Dataverse capacity each seat adds to the tenant's pool (Power Apps
                                Premium and Power Automate Premium: 250 MB of database and 2 GB of file). A cut gives it
                                up, so a cut that would take the pool under what is used costs add-on capacity.
    Seeded where an administrator has not set them.
*/
IF COL_LENGTH(N'dash.CostPrice', N'TierFromSeats') IS NULL
    ALTER TABLE dash.CostPrice ADD TierFromSeats INT NULL, TierPrice DECIMAL(19, 4) NULL;
/* Seats kept unassigned on purpose. SparePercent: the share of the seats bought kept spare for joiners and
   moves (NULL: the SpareSeatPercent setting, 10 when installed); ForCapacity: the license is bought for the capacity
   or volume price it brings, so its unassigned seats are never a saving. */
IF COL_LENGTH(N'dash.CostPrice', N'SparePercent') IS NULL
    ALTER TABLE dash.CostPrice ADD SparePercent DECIMAL(5, 2) NULL, ForCapacity BIT NULL;
/* The pay-as-you-go cost of an interaction, which the pages took as 0.12 when it was never set, now a row the register can show. */
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = 'PaygInteractionCost')
    INSERT INTO dash.Setting (Name, Value, Description) VALUES ('PaygInteractionCost', N'0.12', N'2.6.9: what one metered agent or work-grounded chat interaction costs without a license (12 Copilot Credits at 0.01), for Better on pay-as-you-go.');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = 'SpareSeatPercent')
    INSERT INTO dash.Setting (Name, Value, Description) VALUES ('SpareSeatPercent', N'10', N'2.6.9: the share of the seats bought that is kept unassigned on purpose, for joiners and moves: unassigned seats within it are not a saving. A license''s own row in the price list can set its own.');
IF COL_LENGTH(N'dash.CostPrice', N'DatabaseGbPerSeat') IS NULL
    ALTER TABLE dash.CostPrice ADD DatabaseGbPerSeat DECIMAL(9, 3) NULL, FileGbPerSeat DECIMAL(9, 3) NULL;
EXEC (N'
UPDATE dash.CostPrice SET TierFromSeats = 2000, TierPrice = 12
WHERE Item = ''POWERAPPS_PER_USER'' AND TierFromSeats IS NULL AND TierPrice IS NULL;
UPDATE p SET DatabaseGbPerSeat = s.Db, FileGbPerSeat = s.Fl
FROM dash.CostPrice AS p
JOIN (VALUES (''POWERAPPS_PER_USER'', 0.25, 2.0), (''POWERAUTOMATE_ATTENDED_RPA'', 0.25, 2.0), (''FLOW_PER_USER'', 0.25, 2.0),
             (''POWERAPPS_PER_APP_NEW'', 0.05, 0.4)) AS s (Item, Db, Fl) ON s.Item = p.Item
WHERE p.DatabaseGbPerSeat IS NULL AND p.FileGbPerSeat IS NULL;');

/*
    The suites (Microsoft 365 and Office 365 E3, E5, E7): their price, their place in the family, and what of
    the priced items above they include. Costs and savings counts as AI spend only what is bought on top of a suite:
    an item a suite includes costs nothing more, and a standalone license of it on a suite's holder is paid twice. A
    suite's own price also buys security, compliance, Teams and more that cannot be split out, so no share of it is
    counted as AI spend; Licensing > Suite fit instead finds who a lower tier would serve (E7 to E5, E5 to E3).
    Includes is a comma-separated list of dash.CostPrice items, and COPILOT for Microsoft 365 Copilot; Covers says
    what else the suite brings, for the page. Prices are list prices in USD as Microsoft published them for July
    2026: set the agreement's in Admin > Targets and assumptions. A row an administrator changed is kept.
*/
IF OBJECT_ID(N'dash.CostSuite', N'U') IS NULL
    CREATE TABLE dash.CostSuite
    (
        SkuPattern   NVARCHAR(100)   NOT NULL CONSTRAINT PK_DashCostSuite PRIMARY KEY,   -- a LIKE pattern on the SKU part number
        Suite        NVARCHAR(100)   NOT NULL,
        Family       NVARCHAR(40)    NOT NULL,   -- Microsoft 365 | Office 365: a move down stays in the family
        Tier         TINYINT         NOT NULL,   -- 3, 5, 7
        MonthlyPrice DECIMAL(19, 4)  NOT NULL,   -- a user a month; 0: not known, so never a move's target
        Currency     NVARCHAR(8)     NULL,       -- NULL: LicenseCurrency
        Includes     NVARCHAR(400)   NOT NULL CONSTRAINT DF_DashCostSuite_Includes DEFAULT (N''),
        Covers       NVARCHAR(400)   NULL,
        Enabled      BIT             NOT NULL CONSTRAINT DF_DashCostSuite_Enabled DEFAULT (1),
        UpdatedBy    NVARCHAR(256)   NULL,
        UpdatedUtc   DATETIME2(0)    NOT NULL CONSTRAINT DF_DashCostSuite_Updated DEFAULT (SYSUTCDATETIME())
    );
/* The first draft's wider patterns, which matched education suites and E3's bot license: gone unless an administrator changed them. */
DELETE FROM dash.CostSuite WHERE UpdatedBy = N'install'
   AND SkuPattern IN (N'SPE_E5%', N'SPE_E3%', N'Microsoft_365_E5%', N'Microsoft_365_E7%', N'M365_E7%', N'SPE_E7%', N'ENTERPRISEPACK%', N'ENTERPRISEPREMIUM%');
MERGE dash.CostSuite AS t
/* Exact part numbers ([_] is an underscore, not a wildcard), so the education suites (ENTERPRISEPREMIUM_STUDENT and the
   like) and E3's unattended license for bots (SPE_E3_RPA1) are not priced as these; E7's are its likely forms. */
USING (VALUES
    (N'SPE[_]E3',                            N'Microsoft 365 E3', N'Microsoft 365', 3, 39, N'',                     N'Power Apps and Power Automate with standard connectors, Copilot Chat, Intune, Entra ID P1. No Power BI Pro.'),
    (N'Microsoft[_]365[_]E3[_](no[_]Teams)', N'Microsoft 365 E3', N'Microsoft 365', 3, 39, N'',                     N'Power Apps and Power Automate with standard connectors, Copilot Chat, Intune, Entra ID P1. No Power BI Pro.'),
    (N'SPE[_]E5',                            N'Microsoft 365 E5', N'Microsoft 365', 5, 60, N'POWER_BI_PRO',         N'E3, with Power BI Pro, Defender for Office 365 and Endpoint P2, Purview, Entra ID P2, Teams Phone and audio conferencing.'),
    (N'SPE[_]E5[_]NOPSTNCONF',               N'Microsoft 365 E5', N'Microsoft 365', 5, 60, N'POWER_BI_PRO',         N'E3, with Power BI Pro, Defender for Office 365 and Endpoint P2, Purview, Entra ID P2, Teams Phone and audio conferencing.'),
    (N'Microsoft[_]365[_]E5[_](no[_]Teams)', N'Microsoft 365 E5', N'Microsoft 365', 5, 60, N'POWER_BI_PRO',         N'E3, with Power BI Pro, Defender for Office 365 and Endpoint P2, Purview, Entra ID P2, Teams Phone and audio conferencing.'),
    (N'Microsoft[_]365[_]E7%',               N'Microsoft 365 E7', N'Microsoft 365', 7, 99, N'COPILOT,POWER_BI_PRO', N'E5, with Microsoft 365 Copilot, Agent 365 and the Entra Suite, as Microsoft announced it in 2026: check against your agreement.'),
    (N'M365[_]E7%',                          N'Microsoft 365 E7', N'Microsoft 365', 7, 99, N'COPILOT,POWER_BI_PRO', N'E5, with Microsoft 365 Copilot, Agent 365 and the Entra Suite, as Microsoft announced it in 2026: check against your agreement.'),
    (N'SPE[_]E7%',                           N'Microsoft 365 E7', N'Microsoft 365', 7, 99, N'COPILOT,POWER_BI_PRO', N'E5, with Microsoft 365 Copilot, Agent 365 and the Entra Suite, as Microsoft announced it in 2026: check against your agreement.'),
    (N'ENTERPRISEPACK',                      N'Office 365 E3',    N'Office 365',    3, 26, N'',                     N'Power Apps and Power Automate with standard connectors, Copilot Chat. No Power BI Pro.'),
    (N'Office[_]365[_]E3[_](no[_]Teams)',    N'Office 365 E3',    N'Office 365',    3, 26, N'',                     N'Power Apps and Power Automate with standard connectors, Copilot Chat. No Power BI Pro.'),
    (N'ENTERPRISEPREMIUM',                   N'Office 365 E5',    N'Office 365',    5, 41, N'POWER_BI_PRO',         N'Office 365 E3, with Power BI Pro, Defender for Office 365 P2, Purview, Teams Phone and audio conferencing.'),
    (N'ENTERPRISEPREMIUM[_]NOPSTNCONF',      N'Office 365 E5',    N'Office 365',    5, 41, N'POWER_BI_PRO',         N'Office 365 E3, with Power BI Pro, Defender for Office 365 P2, Purview, Teams Phone and audio conferencing.'),
    (N'Office[_]365[_]E5[_](no[_]Teams)',    N'Office 365 E5',    N'Office 365',    5, 41, N'POWER_BI_PRO',         N'Office 365 E3, with Power BI Pro, Defender for Office 365 P2, Purview, Teams Phone and audio conferencing.')
) AS s (SkuPattern, Suite, Family, Tier, MonthlyPrice, Includes, Covers)
ON t.SkuPattern = s.SkuPattern
WHEN NOT MATCHED THEN INSERT (SkuPattern, Suite, Family, Tier, MonthlyPrice, Includes, Covers, UpdatedBy)
    VALUES (s.SkuPattern, s.Suite, s.Family, s.Tier, s.MonthlyPrice, s.Includes, s.Covers, N'install');

/* The license pool's suite mark, also added here so the dashboard reads it before the next license lookup
   runs the enrichment's own schema (Create-CopilotEnrichmentSchema.sql adds it too). */
IF OBJECT_ID(N'audit.LicenseSku', N'U') IS NOT NULL AND COL_LENGTH(N'audit.LicenseSku', N'CopilotInSuite') IS NULL
    ALTER TABLE audit.LicenseSku ADD CopilotInSuite BIT NULL;

/* Dash.CopilotSuiteHolder is everyone who holds a suite with Copilot inside (E7), with the add-on or not;
   dash.CopilotSuiteOnly, the people who hold Microsoft 365 Copilot only through a suite and not as the add-on as well: their
   Copilot cannot be taken off alone, so they are never on a list to revoke. A view the dashboard reads, defined in
   full once the license pool and its suite mark exist, and empty until then; Create-CopilotEnrichmentSchema.sql and
   Create-CopilotDashboardSchema.sql both write it, so whichever runs last with the tables there leaves the full one. */
IF SCHEMA_ID(N'dash') IS NOT NULL
BEGIN
    IF OBJECT_ID(N'audit.UserLicenseSku', N'U') IS NOT NULL AND COL_LENGTH(N'audit.LicenseSku', N'CopilotInSuite') IS NOT NULL
    BEGIN
        EXEC (N'CREATE OR ALTER VIEW dash.CopilotSuiteOnly AS
SELECT DISTINCT su.UserPrincipalName AS Upn
FROM audit.UserLicenseSku AS su JOIN audit.LicenseSku AS ss ON ss.SkuId = su.SkuId
WHERE ss.CopilotInSuite = 1
  AND NOT EXISTS (SELECT 1 FROM audit.UserLicenseSku AS au JOIN audit.LicenseSku AS sa ON sa.SkuId = au.SkuId
                  WHERE au.UserPrincipalName = su.UserPrincipalName AND sa.IsCopilot = 1 AND ISNULL(sa.CopilotInSuite, 0) = 0
                    AND sa.SkuPartNumber NOT LIKE N''%STUDIO%'');');
        EXEC (N'CREATE OR ALTER VIEW dash.CopilotSuiteHolder AS
SELECT DISTINCT su.UserPrincipalName AS Upn
FROM audit.UserLicenseSku AS su JOIN audit.LicenseSku AS ss ON ss.SkuId = su.SkuId
WHERE ss.CopilotInSuite = 1;');
    END
    ELSE
    BEGIN
        IF OBJECT_ID(N'dash.CopilotSuiteOnly', N'V') IS NULL
            EXEC (N'CREATE VIEW dash.CopilotSuiteOnly AS SELECT CAST(NULL AS NVARCHAR(512)) AS Upn WHERE 1 = 0;');
        IF OBJECT_ID(N'dash.CopilotSuiteHolder', N'V') IS NULL
            EXEC (N'CREATE VIEW dash.CopilotSuiteHolder AS SELECT CAST(NULL AS NVARCHAR(512)) AS Upn WHERE 1 = 0;');
    END;
END;

/*
    The product name for each license's part number, so pages say "Microsoft 365 E5", not SPE_E5. Microsoft
    Graph gives a tenant's licenses by part number only. Seeded with Microsoft's names for the common ones (Product
    names and service plan identifiers for licensing); an administrator names the rest, or renames one, in
    Admin > Value names, and a row they set is kept on every install. A part number with no row is shown as it is,
    or by its price list name (dash.CostPrice) where it has one.
*/
IF OBJECT_ID(N'dash.SkuName', N'U') IS NULL
    CREATE TABLE dash.SkuName
    (
        SkuPartNumber NVARCHAR(100)  NOT NULL CONSTRAINT PK_DashSkuName PRIMARY KEY,
        ProductName   NVARCHAR(200)  NOT NULL,
        UpdatedBy     NVARCHAR(256)  NULL,
        UpdatedUtc    DATETIME2(0)   NOT NULL CONSTRAINT DF_DashSkuName_Updated DEFAULT (SYSUTCDATETIME())
    );
MERGE dash.SkuName AS t
USING (VALUES
    (N'Microsoft_365_Copilot',          N'Microsoft 365 Copilot'),
    (N'SPE_E3',                         N'Microsoft 365 E3'),
    (N'SPE_E5',                         N'Microsoft 365 E5'),
    (N'SPE_F1',                         N'Microsoft 365 F3'),
    (N'M365_F1',                        N'Microsoft 365 F1'),
    (N'ENTERPRISEPACK',                 N'Office 365 E3'),
    (N'ENTERPRISEPREMIUM',              N'Office 365 E5'),
    (N'STANDARDPACK',                   N'Office 365 E1'),
    (N'DESKLESSPACK',                   N'Office 365 F3'),
    (N'SPB',                            N'Microsoft 365 Business Premium'),
    (N'O365_BUSINESS_PREMIUM',          N'Microsoft 365 Business Standard'),
    (N'O365_BUSINESS_ESSENTIALS',       N'Microsoft 365 Business Basic'),
    (N'DEVELOPERPACK_E5',               N'Microsoft 365 E5 Developer'),
    (N'EMS',                            N'Enterprise Mobility + Security E3'),
    (N'EMSPREMIUM',                     N'Enterprise Mobility + Security E5'),
    (N'AAD_PREMIUM',                    N'Microsoft Entra ID P1'),
    (N'AAD_PREMIUM_P2',                 N'Microsoft Entra ID P2'),
    (N'EXCHANGESTANDARD',               N'Exchange Online (Plan 1)'),
    (N'EXCHANGEENTERPRISE',             N'Exchange Online (Plan 2)'),
    (N'VISIOCLIENT',                    N'Visio Plan 2'),
    (N'PROJECTPROFESSIONAL',            N'Project Plan 3'),
    (N'Microsoft_Teams_Premium',        N'Microsoft Teams Premium'),
    (N'TEAMS_EXPLORATORY',              N'Microsoft Teams Exploratory'),
    (N'MCOEV',                          N'Microsoft Teams Phone Standard'),
    (N'MCOMEETADV',                     N'Microsoft 365 Audio Conferencing'),
    (N'POWER_BI_PRO',                   N'Power BI Pro'),
    (N'PBI_PREMIUM_PER_USER',           N'Power BI Premium Per User'),
    (N'POWER_BI_STANDARD',              N'Microsoft Fabric (Free)'),
    (N'POWERAPPS_PER_USER',             N'Power Apps Premium'),
    (N'POWERAPPS_DEV',                  N'Power Apps for Developer'),
    (N'POWERAPPS_VIRAL',                N'Power Apps Plan 2 Trial'),
    (N'POWERAUTOMATE_ATTENDED_RPA',     N'Power Automate Premium'),
    (N'POWERAUTOMATE_UNATTENDED_RPA',   N'Power Automate Process'),
    (N'FLOW_PER_USER',                  N'Power Automate per user plan'),
    (N'FLOW_FREE',                      N'Power Automate Free')
) AS s (SkuPartNumber, ProductName)
ON t.SkuPartNumber = s.SkuPartNumber
WHEN NOT MATCHED THEN INSERT (SkuPartNumber, ProductName, UpdatedBy) VALUES (s.SkuPartNumber, s.ProductName, N'install');

/* Roles granted to people (by UPN) or AD groups (DOMAIN\Group). */
IF OBJECT_ID(N'dash.RoleGrant', N'U') IS NULL
    CREATE TABLE dash.RoleGrant
    (
        GrantId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashRoleGrant PRIMARY KEY,
        Principal     NVARCHAR(256)   NOT NULL,   -- a UPN, or DOMAIN\Group
        PrincipalType VARCHAR(8)      NOT NULL CONSTRAINT CK_DashRoleGrant_Type CHECK (PrincipalType IN ('User', 'Group')),
        Role          VARCHAR(32)     NOT NULL CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
                          ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections')),
        Note          NVARCHAR(400)   NULL,
        GrantedBy     NVARCHAR(256)   NOT NULL,
        GrantedUtc    DATETIME2(0)    NOT NULL CONSTRAINT DF_DashRoleGrant_Granted DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_DashRoleGrant UNIQUE (Principal, Role)
    );

/* An Admin grant can be limited to some of the Admin pages: their paths, comma-separated
   (/admin/health,/admin/audit). NULL, as on every grant before, is the whole role. Other roles leave it NULL. */
IF COL_LENGTH(N'dash.RoleGrant', N'Pages') IS NULL ALTER TABLE dash.RoleGrant ADD Pages NVARCHAR(1000) NULL;
/* The 2.6.4 build that was withdrawn kept such pages under a role of its own, Persona. Where a database has any, they
   become Admin grants limited to the same pages (an Admin grant the same person already holds wins), and the role's
   check goes back to the eight roles. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition LIKE N'%Persona%')
BEGIN
    EXEC (N'DELETE p FROM dash.RoleGrant AS p
            WHERE p.Role = ''Persona'' AND (NULLIF(LTRIM(RTRIM(p.Pages)), N'''') IS NULL
                  OR EXISTS (SELECT 1 FROM dash.RoleGrant AS a WHERE a.Principal = p.Principal AND a.Role = ''Admin''));');
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    UPDATE dash.RoleGrant SET Role = 'Admin' WHERE Role = 'Persona';
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted'));
END;

/* The Governance Workbench's three page roles (Governance, GovernanceOperator, GovernanceAuditor) join the eight; then
   Restricted, a role that was withdrawn before use (accepted, never read); then Sections, a grant of the menu sections
   it names (the Sections column below). A database whose check lacks any of them has it widened. Nothing already
   granted changes. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''Sections''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections'));
END;
/* Then Preview, the beta reports a grant ticks (in its Pages column), and Stories, the success stories' curators. Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''Stories''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories'));
END;
/* Then Platforms, the AI platforms section's lists that name people (the GitHub Copilot seats). Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''Platforms''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms'));
END;
/* Then AdhocReporting, the Ad hoc reporting section (Agent usage, User usage). Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''AdhocReporting''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting'));
END;
/* Then WeeklyReport, the Weekly report section: the weekly Copilot email's figures, company-wide, no names. Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''WeeklyReport''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting', 'WeeklyReport'));
END;

/* With sign-in through Entra ID, a grant to an Entra group names it as entra:<object ID>, with the ID kept in a column
   of its own and the group's name as it was when granted, for the lists. NULL on every grant to a UPN or to DOMAIN\name. */
IF COL_LENGTH(N'dash.RoleGrant', N'PrincipalObjectId') IS NULL ALTER TABLE dash.RoleGrant ADD PrincipalObjectId UNIQUEIDENTIFIER NULL;
IF COL_LENGTH(N'dash.RoleGrant', N'PrincipalName') IS NULL ALTER TABLE dash.RoleGrant ADD PrincipalName NVARCHAR(256) NULL;
/* Across the whole organization: a persona role (Adoption, Licensing, Security, Compliance, Agents, Enablement) held
   with it shows that role's pages for the whole organization, where without it they show the holder's own part. It
   widens nothing else: other sections, the minimum group size and privacy mode apply as before. 0 on every grant before. */
IF COL_LENGTH(N'dash.RoleGrant', N'OrgWide') IS NULL
    ALTER TABLE dash.RoleGrant ADD OrgWide BIT NOT NULL CONSTRAINT DF_DashRoleGrant_OrgWide DEFAULT (0);
/* A Sections grant (Role 'Sections') names the menu sections it opens, comma-separated keys (leadership,licensing,
   wb-ownership), and whether the lists that name people show in them; OrgWide, held with it, shows those sections for
   the whole organization. Every section needs a grant that opens it: a section no grant opens is not in the person's
   menu and its pages are refused. NULL and 0 on every other grant. */
IF COL_LENGTH(N'dash.RoleGrant', N'Sections') IS NULL ALTER TABLE dash.RoleGrant ADD Sections NVARCHAR(1000) NULL;
IF COL_LENGTH(N'dash.RoleGrant', N'NamedPeople') IS NULL
    ALTER TABLE dash.RoleGrant ADD NamedPeople BIT NOT NULL CONSTRAINT DF_DashRoleGrant_NamedPeople DEFAULT (0);

/* Access profiles: a named bundle of roles (each with or without the whole organization) and Admin pages, granted
   to people and groups as one. Changing a profile changes it for everyone who holds it. Grants role by role keep working. */
IF OBJECT_ID(N'dash.AccessProfile', N'U') IS NULL
    CREATE TABLE dash.AccessProfile
    (
        ProfileId         INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashAccessProfile PRIMARY KEY,
        Name              NVARCHAR(100)   NOT NULL CONSTRAINT UQ_DashAccessProfile_Name UNIQUE,
        Description       NVARCHAR(400)   NULL,
        OwnerUpn          NVARCHAR(256)   NULL,       -- who answers for it
        ApproverPrincipal NVARCHAR(256)   NULL,       -- who approves a request for it, as told to the person asking
        MaxDays           INT             NULL,       -- how long access lasts, as the access package that grants it says
        RequestUrl        NVARCHAR(1000)  NULL,       -- where to ask for it: a My Access link to its access package
        UpdatedBy         NVARCHAR(256)   NOT NULL,
        UpdatedUtc        DATETIME2(0)    NOT NULL CONSTRAINT DF_DashAccessProfile_Updated DEFAULT (SYSUTCDATETIME())
    );
IF OBJECT_ID(N'dash.AccessProfileRole', N'U') IS NULL
    CREATE TABLE dash.AccessProfileRole
    (
        ProfileId   INT             NOT NULL CONSTRAINT FK_DashAccessProfileRole_Profile REFERENCES dash.AccessProfile (ProfileId) ON DELETE CASCADE,
        Role        VARCHAR(32)     NOT NULL CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
                        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections')),
        OrgWide     BIT             NOT NULL CONSTRAINT DF_DashAccessProfileRole_OrgWide DEFAULT (0),
        Pages       NVARCHAR(1000)  NULL,       -- for Admin: the Admin pages, as on dash.RoleGrant; NULL is every page
        CONSTRAINT PK_DashAccessProfileRole PRIMARY KEY (ProfileId, Role)
    );
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''Sections''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections'));
END;
/* A profile can give Stories too (Preview is granted on its own, with its beta reports). Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''Stories''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories'));
END;
/* And Platforms. Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''Platforms''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms'));
END;
/* And AdhocReporting. Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''AdhocReporting''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting'));
END;
/* And WeeklyReport. Widened only. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''WeeklyReport''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting', 'WeeklyReport'));
END;
/* Then GlossaryManager: the glossary's review, for the Center of Excellence; no usage data. Widened only, on both tables. */
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashRoleGrant_Role' AND parent_object_id = OBJECT_ID(N'dash.RoleGrant') AND definition NOT LIKE N'%''GlossaryManager''%')
BEGIN
    ALTER TABLE dash.RoleGrant DROP CONSTRAINT CK_DashRoleGrant_Role;
    ALTER TABLE dash.RoleGrant ADD CONSTRAINT CK_DashRoleGrant_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting', 'WeeklyReport', 'GlossaryManager'));
END;
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_DashAccessProfileRole_Role' AND parent_object_id = OBJECT_ID(N'dash.AccessProfileRole') AND definition NOT LIKE N'%''GlossaryManager''%')
BEGIN
    ALTER TABLE dash.AccessProfileRole DROP CONSTRAINT CK_DashAccessProfileRole_Role;
    ALTER TABLE dash.AccessProfileRole ADD CONSTRAINT CK_DashAccessProfileRole_Role CHECK (Role IN
        ('Admin', 'Organization', 'Adoption', 'Licensing', 'Security', 'Compliance', 'Agents', 'Enablement', 'Governance', 'GovernanceOperator', 'GovernanceAuditor', 'Restricted', 'Sections', 'Preview', 'Stories', 'Platforms', 'AdhocReporting', 'WeeklyReport', 'GlossaryManager'));
END;
/* A profile's Sections row names its sections and whether the named lists show, as a Sections grant does. */
IF COL_LENGTH(N'dash.AccessProfileRole', N'Sections') IS NULL ALTER TABLE dash.AccessProfileRole ADD Sections NVARCHAR(1000) NULL;
IF COL_LENGTH(N'dash.AccessProfileRole', N'NamedPeople') IS NULL
    ALTER TABLE dash.AccessProfileRole ADD NamedPeople BIT NOT NULL CONSTRAINT DF_DashAccessProfileRole_NamedPeople DEFAULT (0);
IF OBJECT_ID(N'dash.ProfileGrant', N'U') IS NULL
    CREATE TABLE dash.ProfileGrant
    (
        GrantId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashProfileGrant PRIMARY KEY,
        Principal         NVARCHAR(256)   NOT NULL,   -- a UPN, DOMAIN\name, or entra:<object ID>, as on dash.RoleGrant
        PrincipalType     VARCHAR(8)      NOT NULL CONSTRAINT CK_DashProfileGrant_Type CHECK (PrincipalType IN ('User', 'Group')),
        PrincipalObjectId UNIQUEIDENTIFIER NULL,
        PrincipalName     NVARCHAR(256)   NULL,
        ProfileId         INT             NOT NULL CONSTRAINT FK_DashProfileGrant_Profile REFERENCES dash.AccessProfile (ProfileId),
        Note              NVARCHAR(400)   NULL,
        GrantedBy         NVARCHAR(256)   NOT NULL,
        GrantedUtc        DATETIME2(0)    NOT NULL CONSTRAINT DF_DashProfileGrant_Granted DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UQ_DashProfileGrant UNIQUE (Principal, ProfileId)
    );

/* What dash.usp_ConvertOlderRoles did with each holder of an older role (Adoption, Licensing, Security, Compliance,
   Agents, Enablement, Platforms): turned into a section grant where that is exactly the same access, or left as it
   is, with the reason. Converted rows are kept as the record; Left rows are the list as it stands after the last run,
   shown on Admin > Access. */
IF OBJECT_ID(N'dash.RoleConversion', N'U') IS NULL
    CREATE TABLE dash.RoleConversion
    (
        ConversionId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashRoleConversion PRIMARY KEY,
        AtUtc        DATETIME2(0)   NOT NULL CONSTRAINT DF_DashRoleConversion_At DEFAULT (SYSUTCDATETIME()),
        Kind         VARCHAR(8)     NOT NULL,   -- Grant (a person or group) or Profile
        Holder       NVARCHAR(256)  NOT NULL,   -- the principal, or the profile's name
        Roles        VARCHAR(200)   NOT NULL,   -- the older roles it held
        Outcome      VARCHAR(10)    NOT NULL,   -- Converted, or Left
        Reason       NVARCHAR(300)  NULL,       -- why it was left
        Sections     NVARCHAR(1000) NULL        -- what its section grant names afterwards
    );

/* Friendly names and owners for agents, set by an administrator: they come before the name the audit log gives. */
IF OBJECT_ID(N'dash.AgentAlias', N'U') IS NULL
    CREATE TABLE dash.AgentAlias
    (
        AgentKey     INT             NOT NULL CONSTRAINT PK_DashAgentAlias PRIMARY KEY,   -- bi.DimAgent, whose keys are stable
        FriendlyName NVARCHAR(200)   NOT NULL,
        Owner        NVARCHAR(256)   NULL,
        Notes        NVARCHAR(400)   NULL,
        UpdatedBy    NVARCHAR(256)   NOT NULL,
        UpdatedUtc   DATETIME2(0)    NOT NULL CONSTRAINT DF_DashAgentAlias_Updated DEFAULT (SYSUTCDATETIME())
    );

/* Names for sensitivity labels, which the audit log records by ID only. */
IF OBJECT_ID(N'dash.SensitivityLabel', N'U') IS NULL
    CREATE TABLE dash.SensitivityLabel
    (
        LabelId     NVARCHAR(64)    NOT NULL CONSTRAINT PK_DashSensitivityLabel PRIMARY KEY,   -- the label GUID
        Name        NVARCHAR(200)   NOT NULL,
        Rank        TINYINT         NULL,       -- ordering, least to most sensitive
        UpdatedBy   NVARCHAR(256)   NOT NULL,
        UpdatedUtc  DATETIME2(0)    NOT NULL CONSTRAINT DF_DashSensitivityLabel_Updated DEFAULT (SYSUTCDATETIME())
    );

/* Every page view, denial, export and admin change. */
IF OBJECT_ID(N'dash.AuditLog', N'U') IS NULL
    CREATE TABLE dash.AuditLog
    (
        LogId     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashAuditLog PRIMARY KEY,
        AtUtc     DATETIME2(0)    NOT NULL CONSTRAINT DF_DashAuditLog_At DEFAULT (SYSUTCDATETIME()),
        Viewer    NVARCHAR(256)   NOT NULL,   -- the resolved UPN, or the Windows name if none
        Kind      VARCHAR(12)     NOT NULL,   -- View | Denied | Export | Admin
        Page      NVARCHAR(200)   NULL,
        Scope     NVARCHAR(400)   NULL,       -- Organization, or the subtree root shown
        Detail    NVARCHAR(2000)  NULL,       -- filters, or what an admin change did
        ClientIp  VARCHAR(64)     NULL,
        INDEX IX_DashAuditLog_At (AtUtc),
        INDEX IX_DashAuditLog_Viewer (Viewer, AtUtc)
    );

/* What a change submitted and altered, as JSON: the values posted (a secret's masked) and the settings and role grants
   before and after, written in the same transaction as the change itself. */
IF COL_LENGTH(N'dash.AuditLog', N'Change') IS NULL
    ALTER TABLE dash.AuditLog ADD Change NVARCHAR(MAX) NULL;

/* Built by dash.usp_RefreshDashboard. */
IF OBJECT_ID(N'dash.Person', N'U') IS NULL
    CREATE TABLE dash.Person
    (
        Upn            NVARCHAR(256)   NOT NULL CONSTRAINT PK_DashPerson PRIMARY KEY,
        DisplayName    NVARCHAR(256)   NULL,
        ManagerUpn     NVARCHAR(256)   NULL,
        Department     NVARCHAR(200)   NULL,
        AccountEnabled BIT             NULL,
        Level          TINYINT         NULL,   -- 1 = OrgTopUpn, 2 = reports to them, ...; NULL when not under the top (or no top set)
        DirectReports  INT             NOT NULL,
        PeopleBelow    INT             NOT NULL,   -- everyone under them, at any depth
        INDEX IX_DashPerson_Manager (ManagerUpn)
    );

/* The person's Windows account SID, from audit.UserDirectory: how a sign-in is matched to a person. */
IF COL_LENGTH(N'dash.Person', N'Sid') IS NULL
    ALTER TABLE dash.Person ADD Sid VARCHAR(184) NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.Person') AND name = N'IX_DashPerson_Sid')
    EXEC (N'CREATE INDEX IX_DashPerson_Sid ON dash.Person (Sid);');
/* The person's Entra ID object ID, from the license tool's lookup: how a sign-in through Entra ID is matched first. */
IF COL_LENGTH(N'dash.Person', N'ObjectId') IS NULL
    ALTER TABLE dash.Person ADD ObjectId UNIQUEIDENTIFIER NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.Person') AND name = N'IX_DashPerson_ObjectId')
    EXEC (N'CREATE INDEX IX_DashPerson_ObjectId ON dash.Person (ObjectId);');

IF OBJECT_ID(N'dash.OrgClosure', N'U') IS NULL
    CREATE TABLE dash.OrgClosure
    (
        AncestorUpn   NVARCHAR(256)   NOT NULL,
        DescendantUpn NVARCHAR(256)   NOT NULL,
        Depth         TINYINT         NOT NULL,   -- 0 = the person themselves
        /* Nonclustered: two UPNs can exceed a clustered key's 900 bytes. It
           covers the lookup (ancestor to the people under them) on its own. */
        CONSTRAINT PK_DashOrgClosure PRIMARY KEY NONCLUSTERED (AncestorUpn, DescendantUpn)
    );

/*
    The directory as it was, day by day. dash.Person and audit.UserDirectory hold today's org chart and account status
    only, and a past day cannot be read back from AD later. From the first refresh after these tables exist,
    dash.usp_RefreshDashboard keeps every change it finds in audit.UserDirectory: one row for each stretch of days over
    which a person's row stayed the same. Licensing > Directory changes and the Person record show them as history,
    what changed and when; every count in every report is still of today's organization.

      dash.PersonHistory   a person as the directory had them from ValidFrom (a day in the reporting time zone) until
                           ValidTo, the day the next row starts; NULL while it is still so. Someone no longer in the
                           directory gets a row with InDirectory = 0. A person on a day D:
                             WHERE ValidFrom <= D AND (ValidTo IS NULL OR ValidTo > D)
      dash.DirectoryDay    each day the directory was compared, and what that found. A day with no row was not
                           compared (no refresh ran, or the directory was empty): a change first seen after such a gap
                           happened somewhere in it. The first day is the baseline: everyone counts as added.

    A second comparison on the same day rewrites that day's rows, so a day holds the directory as last seen on it.
*/
IF OBJECT_ID(N'dash.PersonHistory', N'U') IS NULL
    CREATE TABLE dash.PersonHistory
    (
        Upn            NVARCHAR(256)   NOT NULL,
        ValidFrom      DATE            NOT NULL,       -- the first day the directory was seen like this
        ValidTo        DATE            NULL,           -- the day the next row starts; NULL: still so
        InDirectory    BIT             NOT NULL CONSTRAINT DF_DashPersonHistory_In DEFAULT (1),   -- 0: no longer in the directory
        DisplayName    NVARCHAR(256)   NULL,
        ManagerUpn     NVARCHAR(256)   NULL,
        Department     NVARCHAR(200)   NULL,
        Division       NVARCHAR(256)   NULL,
        JobTitle       NVARCHAR(128)   NULL,
        EmployeeType   NVARCHAR(32)    NULL,
        Company        NVARCHAR(64)    NULL,
        Office         NVARCHAR(128)   NULL,
        City           NVARCHAR(128)   NULL,
        Country        NVARCHAR(128)   NULL,
        AccountEnabled BIT             NULL,
        RecordedUtc    DATETIME2(0)    NOT NULL CONSTRAINT DF_DashPersonHistory_Recorded DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DashPersonHistory PRIMARY KEY CLUSTERED (Upn, ValidFrom),
        INDEX IX_DashPersonHistory_Open (ValidTo, Upn),
        INDEX IX_DashPersonHistory_Manager (ManagerUpn, ValidFrom)
    );

IF OBJECT_ID(N'dash.DirectoryDay', N'U') IS NULL
    CREATE TABLE dash.DirectoryDay
    (
        [Day]        DATE          NOT NULL CONSTRAINT PK_DashDirectoryDay PRIMARY KEY,   -- in the reporting time zone
        People       INT           NOT NULL,           -- in the directory that day
        Enabled      INT           NOT NULL,           -- of those, accounts enabled
        Added        INT           NOT NULL,           -- new to the directory, or back in it
        Changed      INT           NOT NULL,           -- a manager, department, title, status or other kept value changed
        [Left]       INT           NOT NULL,           -- no longer in the directory
        RecordedUtc  DATETIME2(0)  NOT NULL CONSTRAINT DF_DashDirectoryDay_Recorded DEFAULT (SYSUTCDATETIME())
    );

/* The rows that start on a day, found by the day: what dash.DirectoryChange reads for a period. */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.PersonHistory') AND name = N'IX_DashPersonHistory_From')
    EXEC (N'CREATE INDEX IX_DashPersonHistory_From ON dash.PersonHistory (ValidFrom, Upn);');

/*
    The history read back. Both show what the directory held and what changed in it, from the first day kept; neither
    is a second way to count people, and no report's figures are worked out from them.

      dash.DirectoryAsOf (@day)   everyone's row on a day: one row per person known by then, as dash.PersonHistory
                                  has them. Someone who had left by that day has InDirectory = 0, so the directory as
                                  it was is WHERE InDirectory = 1. A day before the first day kept gives no rows; a day
                                  after the last comparison gives the directory as last seen.
      dash.DirectoryChange        one row per change, on the day (Day) the comparison first saw it:
                                    Joined      new to the directory (FromValue NULL), or back in it after leaving.
                                                The first day kept is left out: everyone was new on it.
                                    Left        no longer in the directory.
                                    Disabled    the account went from enabled to disabled.
                                    Enabled     the account went from disabled to enabled.
                                    Manager, Department, JobTitle
                                                the value changed between two days the person was in the directory;
                                                FromValue and ToValue hold it before and after (the manager's sign-in).
                                  One day's row of a person can give several changes. A change first seen after days
                                  that were not compared happened somewhere in them.
*/
EXEC (N'
CREATE OR ALTER FUNCTION dash.DirectoryAsOf (@day DATE)
RETURNS TABLE
AS
RETURN
SELECT h.Upn, h.ValidFrom, h.ValidTo, h.InDirectory, h.DisplayName, h.ManagerUpn, h.Department, h.Division, h.JobTitle,
       h.EmployeeType, h.Company, h.Office, h.City, h.Country, h.AccountEnabled, h.RecordedUtc
FROM dash.PersonHistory AS h
WHERE h.ValidFrom <= @day AND (h.ValidTo IS NULL OR h.ValidTo > @day);');

/* Each row of dash.PersonHistory against the row it ended (the same person, ValidTo = this row's ValidFrom, found
   on the clustered key), and each kind of change the two show as a row of its own. */
EXEC (N'
CREATE OR ALTER VIEW dash.DirectoryChange
AS
SELECT h.Upn, h.ValidFrom AS [Day], v.Kind, v.FromValue, v.ToValue
FROM dash.PersonHistory AS h
LEFT JOIN dash.PersonHistory AS p ON p.Upn = h.Upn AND p.ValidTo = h.ValidFrom
CROSS APPLY (VALUES
    (N''Joined'', CASE WHEN h.InDirectory = 1 AND (p.InDirectory = 0 OR (p.Upn IS NULL AND h.ValidFrom > (SELECT MIN(d.[Day]) FROM dash.DirectoryDay AS d))) THEN 1 ELSE 0 END,
        CASE WHEN p.Upn IS NULL THEN NULL ELSE CAST(N''Not in the directory'' AS NVARCHAR(256)) END, CAST(N''In the directory'' AS NVARCHAR(256))),
    (N''Left'', CASE WHEN h.InDirectory = 0 AND p.InDirectory = 1 THEN 1 ELSE 0 END, N''In the directory'', N''Not in the directory''),
    (N''Disabled'', CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 AND p.AccountEnabled = 1 AND h.AccountEnabled = 0 THEN 1 ELSE 0 END, N''Enabled'', N''Disabled''),
    (N''Enabled'', CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 AND p.AccountEnabled = 0 AND h.AccountEnabled = 1 THEN 1 ELSE 0 END, N''Disabled'', N''Enabled''),
    (N''Manager'', CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 AND ISNULL(p.ManagerUpn, N'''') <> ISNULL(h.ManagerUpn, N'''') THEN 1 ELSE 0 END, p.ManagerUpn, h.ManagerUpn),
    (N''Department'', CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 AND ISNULL(p.Department, N'''') <> ISNULL(h.Department, N'''') THEN 1 ELSE 0 END, p.Department, h.Department),
    (N''JobTitle'', CASE WHEN h.InDirectory = 1 AND p.InDirectory = 1 AND ISNULL(p.JobTitle, N'''') <> ISNULL(h.JobTitle, N'''') THEN 1 ELSE 0 END, p.JobTitle, h.JobTitle)
    ) AS v (Kind, Hit, FromValue, ToValue)
WHERE v.Hit = 1;');

IF OBJECT_ID(N'dash.UserDay', N'U') IS NULL
    CREATE TABLE dash.UserDay
    (
        DateKey           INT     NOT NULL,   -- bi.DimDate, in the reporting time zone
        UserKey           INT     NOT NULL,   -- bi.DimUser
        Interactions      INT     NOT NULL,
        Prompts           INT     NOT NULL,
        AppsUsed          TINYINT NOT NULL,
        AgentInteractions INT     NOT NULL,   -- interactions with an agent, not Copilot itself
        WebGrounded       INT     NOT NULL,
        ChatInteractions  INT     NOT NULL,   -- in Copilot Chat apps (bi.DimApp.AppCategory)
        LicensedUse       INT     NOT NULL,   -- interactions made while licensed
        Jailbreak         INT     NOT NULL,
        PromptInjection   INT     NOT NULL,
        BlockedResource   INT     NOT NULL,
        LabeledContent   INT     NOT NULL,   -- interactions that touched sensitivity-labeled content
        Sessions          INT     NOT NULL,   -- sessions that started that day
        MultiTurnSessions INT     NOT NULL,
        PremiumUse        INT     NOT NULL CONSTRAINT DF_DashUserDay_Premium DEFAULT (0),   -- licensed interactions that needed the license
        CONSTRAINT PK_DashUserDay PRIMARY KEY (DateKey, UserKey),
        INDEX IX_DashUserDay_User (UserKey, DateKey)
    );

/* Use that needs the Premium license. Zero until the rollups are rebuilt once (dash.usp_RefreshDashboard with no date). */
IF COL_LENGTH(N'dash.UserDay', N'PremiumUse') IS NULL
    ALTER TABLE dash.UserDay ADD PremiumUse INT NOT NULL CONSTRAINT DF_DashUserDay_Premium DEFAULT (0);

/*
    Sensitivity labels and SharePoint sites Copilot touched, per person per day:
    Label (a label id on content an interaction read), Site (the site of labeled
    content it read) and Blocked (the site of content it was blocked from). Sites
    are cut to https://host/sites/name, or /personal/name for OneDrive.
*/
IF OBJECT_ID(N'dash.ResourceDay', N'U') IS NULL
    CREATE TABLE dash.ResourceDay
    (
        DateKey      INT            NOT NULL,
        UserKey      INT            NOT NULL,
        Kind         VARCHAR(8)     NOT NULL CONSTRAINT CK_DashResourceDay_Kind CHECK (Kind IN ('Label', 'Site', 'Blocked')),
        Item         NVARCHAR(400)  NOT NULL,
        Interactions INT            NOT NULL,
        CONSTRAINT PK_DashResourceDay PRIMARY KEY (DateKey, Kind, UserKey, Item)
    );

/*
    The interactions with a security signal, a few in every thousand, each with the record id the triage
    is kept under. Security > Flagged interactions lists them from here: reading the record ids of the flagged
    rows out of bi.FactInteraction costs a pass over that column for the whole fact (4 seconds at 40 million).
*/
IF OBJECT_ID(N'dash.FlaggedInteraction', N'U') IS NULL
BEGIN
    CREATE TABLE dash.FlaggedInteraction
    (
        DateKey                 INT           NOT NULL,
        UserKey                 INT           NOT NULL,
        RecordId                NVARCHAR(450) NOT NULL,
        ActivityHour            DATETIME2(0)  NOT NULL,
        AppKey                  INT           NOT NULL,
        AgentKey                INT           NOT NULL,
        JailbreakDetected       BIT           NOT NULL,
        PromptInjectionDetected BIT           NOT NULL,
        HasBlockedResource      BIT           NOT NULL
    );
    CREATE CLUSTERED INDEX CX_DashFlaggedInteraction ON dash.FlaggedInteraction (DateKey, UserKey);
END;

/*
    3.9.8: what lies behind each flagged interaction. P: a Purview policy that blocked a resource the interaction
    read, by name (by id or type where the record names none); R: that policy with the rule that matched, where the
    record names one; L: the sensitivity label (its id) on content the interaction read. A few rows a flagged
    interaction, kept by dash.usp_RefreshDashboard with dash.FlaggedInteraction. Security signals counts blocks by
    policy from here, and Flagged interactions shows each one's policy and most sensitive label: the label is
    ranked when the page is read, so a change to the ranks on Admin > Reference data shows at once.
*/
IF OBJECT_ID(N'dash.FlaggedItem', N'U') IS NULL
BEGIN
    CREATE TABLE dash.FlaggedItem
    (
        DateKey   INT           NOT NULL,
        UserKey   INT           NOT NULL,
        RecordId  NVARCHAR(450) NOT NULL,
        Kind      CHAR(1)       NOT NULL,   -- P policy, R policy and rule, L label id
        Item      NVARCHAR(400) NOT NULL
    );
    CREATE CLUSTERED INDEX CX_DashFlaggedItem ON dash.FlaggedItem (DateKey, UserKey);
END;

/*
    Columnstore copies of the two rollups. The pages read a year of them
    for a whole organization at a time (6 and 12 million rows at 70,000 people),
    which the row-store keys scan in seconds and a columnstore in a fraction of
    one. The refresh truncates and bulk-loads both, which a columnstore takes.
*/
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.UserDay') AND name = N'NCCI_DashUserDay')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashUserDay ON dash.UserDay
          (DateKey, UserKey, Interactions, Prompts, AppsUsed, AgentInteractions, WebGrounded, ChatInteractions, LicensedUse,
           Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, PremiumUse);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.ResourceDay') AND name = N'NCCI_DashResourceDay')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashResourceDay ON dash.ResourceDay (DateKey, UserKey, Kind, Item, Interactions);');

/* When each agent was first and last used: bi.DimAgent.FirstSeenUtc is when a refresh first saw it. */
IF OBJECT_ID(N'dash.AgentUse', N'U') IS NULL
    CREATE TABLE dash.AgentUse
    (
        AgentKey     INT     NOT NULL CONSTRAINT PK_DashAgentUse PRIMARY KEY,
        FirstDateKey INT     NOT NULL,
        LastDateKey  INT     NOT NULL,
        Interactions BIGINT  NOT NULL
    );

/*
    Totals the pages read instead of summing dash.UserDay or bi.FactInteraction themselves, each rebuilt by
    dash.usp_RefreshDashboard after dash.UserDay. With two years of 160 million interactions (210,000 people,
    28 million person-days), a page that counted people over 730 days or All data summed every person-day, or every
    interaction, on its first visit: 2 to 40 seconds, several queries a page.

      dash.UserWeek      per person per Saturday-to-Friday week: the weekly trends count each person once a week
                         from here, not from their days.
      dash.UserPeriod    per person, their sums over each period a page offers (7 days to All data, Days 0 being
                         All data), for the last two days the data can end on. A period that ends on another day
                         is summed from dash.UserDay as before.
      dash.AdoptionDay   per person per day, when they had used Copilot with a license on that day or one of the
                         27 before it: Adoption rate counts these at each point.
      dash.UserActivity  per person, the first and last day they used Copilot.

    None of them holds whether a person held a license: bi.usp_RefreshBi rebuilds bi.FactLicensedDay whole, so the
    pages still read it there. None holds whether an account is enabled: that is today's, read from bi.DimUser.
*/
IF OBJECT_ID(N'dash.UserWeek', N'U') IS NULL
    CREATE TABLE dash.UserWeek
    (
        WeekEnding        DATE    NOT NULL,   -- bi.DimDate.WeekEnding: the Friday ending the week
        UserKey           INT     NOT NULL,
        ActiveDays        TINYINT NOT NULL,   -- days of the week with an interaction
        Interactions      INT     NOT NULL,
        Prompts           INT     NOT NULL,
        AgentInteractions INT     NOT NULL,
        WebGrounded       INT     NOT NULL,
        ChatInteractions  INT     NOT NULL,
        LicensedUse       INT     NOT NULL,
        PremiumUse        INT     NOT NULL,
        Jailbreak         INT     NOT NULL,
        PromptInjection   INT     NOT NULL,
        BlockedResource   INT     NOT NULL,
        LabeledContent    INT     NOT NULL,
        Sessions          INT     NOT NULL,
        MultiTurnSessions INT     NOT NULL,
        CONSTRAINT PK_DashUserWeek PRIMARY KEY (WeekEnding, UserKey)
    );
/* Whether the person held a license on the week's last day (bi.FactLicensedDay): a trend's "licensed at the end of
   the point" read with the week. bi.usp_RefreshBi rebuilds the license days whole, so each refresh rebuilds
   dash.UserWeek whole too. */
IF COL_LENGTH(N'dash.UserWeek', N'HeldAtEnd') IS NULL
    ALTER TABLE dash.UserWeek ADD HeldAtEnd BIT NOT NULL CONSTRAINT DF_DashUserWeek_HeldAtEnd DEFAULT (0);
/* A columnstore made before the column was added does not hold it: made again with it. */
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.UserWeek') AND name = N'NCCI_DashUserWeek')
   AND NOT EXISTS (SELECT 1 FROM sys.index_columns AS ic JOIN sys.indexes AS i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                   WHERE i.object_id = OBJECT_ID(N'dash.UserWeek') AND i.name = N'NCCI_DashUserWeek' AND COL_NAME(ic.object_id, ic.column_id) = N'HeldAtEnd')
    DROP INDEX NCCI_DashUserWeek ON dash.UserWeek;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.UserWeek') AND name = N'NCCI_DashUserWeek')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashUserWeek ON dash.UserWeek
          (WeekEnding, UserKey, ActiveDays, Interactions, Prompts, AgentInteractions, WebGrounded, ChatInteractions, LicensedUse,
           PremiumUse, Jailbreak, PromptInjection, BlockedResource, LabeledContent, Sessions, MultiTurnSessions, HeldAtEnd);');

IF OBJECT_ID(N'dash.UserPeriod', N'U') IS NULL
    CREATE TABLE dash.UserPeriod
    (
        EndKey            INT      NOT NULL,   -- the period's last day
        Days              SMALLINT NOT NULL,   -- the period chosen: 7, 14, 30, 90, 180, 365 or 730 days, or 0 for All data
        UserKey           INT      NOT NULL,
        ActiveDays        SMALLINT NOT NULL,   -- days with an interaction
        PremiumDays       SMALLINT NOT NULL,   -- days with Premium use
        LastActiveKey     INT      NULL,       -- the last day with an interaction
        MostApps          TINYINT  NOT NULL,   -- the most apps used in one day
        Interactions      INT      NOT NULL,
        Prompts           INT      NOT NULL,
        AgentInteractions INT      NOT NULL,
        WebGrounded       INT      NOT NULL,
        ChatInteractions  INT      NOT NULL,
        LicensedUse       INT      NOT NULL,
        PremiumUse        INT      NOT NULL,
        Jailbreak         INT      NOT NULL,
        PromptInjection   INT      NOT NULL,
        BlockedResource   INT      NOT NULL,
        LabeledContent    INT      NOT NULL,
        Sessions          INT      NOT NULL,
        MultiTurnSessions INT      NOT NULL,
        CONSTRAINT PK_DashUserPeriod PRIMARY KEY (EndKey, Days, UserKey)
    );
/* The person's interactions in the period on days they held a license (bi.FactLicensedDay): what the cost pages count
   as use of a license. Rebuilt with the rest of the row. */
IF COL_LENGTH(N'dash.UserPeriod', N'HeldUse') IS NULL
    ALTER TABLE dash.UserPeriod ADD HeldUse INT NOT NULL CONSTRAINT DF_DashUserPeriod_HeldUse DEFAULT (0);

/*
    The whole organization's license holders on each day: everyone holding one (bi.FactLicensedDay), those with an
    account enabled today, and those of them adopted (dash.AdoptionDay). A trend for the whole organization reads its
    points' last days here, where it met 15 million license rows a visit at two years. Rebuilt whole by each refresh,
    as the license days and the enabled flags are.
*/
IF OBJECT_ID(N'dash.HeldDay', N'U') IS NULL
    CREATE TABLE dash.HeldDay
    (
        DateKey         INT NOT NULL CONSTRAINT PK_DashHeldDay PRIMARY KEY,
        Held            INT NOT NULL,   -- people holding a license that day
        HeldEnabled     INT NOT NULL,   -- of them, accounts enabled today
        AdoptedEnabled  INT NOT NULL    -- of those, adopted that day (dash.AdoptionDay)
    );

IF OBJECT_ID(N'dash.AdoptionDay', N'U') IS NULL
    CREATE TABLE dash.AdoptionDay
    (
        DateKey INT NOT NULL,
        UserKey INT NOT NULL,
        CONSTRAINT PK_DashAdoptionDay PRIMARY KEY (DateKey, UserKey)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.AdoptionDay') AND name = N'NCCI_DashAdoptionDay')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashAdoptionDay ON dash.AdoptionDay (DateKey, UserKey);');

IF OBJECT_ID(N'dash.UserActivity', N'U') IS NULL
    CREATE TABLE dash.UserActivity
    (
        UserKey        INT NOT NULL CONSTRAINT PK_DashUserActivity PRIMARY KEY,
        FirstActiveKey INT NULL,   -- the first day with an interaction; NULL when a person has rows but none
        LastActiveKey  INT NULL
    );

/*
    Each person's use of each app and each agent, for the pages that count people per app or agent (Apps, Agents,
    Engagement, Models and web search). They counted each person's days in each one from bi.FactInteraction on every
    first visit: 37 to 42 seconds at 730 days and 160 million interactions.

      dash.UserItemDay     per person per day per app (Kind A, Item = bi.DimApp.AppKey) or agent (Kind G, Item =
                           bi.DimAgent.AgentKey, never the "(none)" agent): kept by dash.usp_RefreshDashboard as
                           dash.UserDay is, from the same day. Also per use case (U, bi.DimUseCase), license type
                           Copilot recorded (L, LicenseTypeKey), model (M, ModelKey), and the interactions with a
                           flag (F: Item 1 memory updated, 2 called another agent, 3 data-loss check deferred).
      dash.UserItemWeek    the same per Saturday-to-Friday week, as dash.UserWeek.
      dash.UserItemPeriod  the same over each period a page offers, as dash.UserPeriod.
*/
IF OBJECT_ID(N'dash.UserItemDay', N'U') IS NULL
    CREATE TABLE dash.UserItemDay
    (
        DateKey      INT     NOT NULL,
        UserKey      INT     NOT NULL,
        Kind         CHAR(1) NOT NULL,   -- A: an app, G: an agent, U: a use case, L: a license type, M: a model, F: a flag
        Item         INT     NOT NULL,   -- the app's, agent's, use case's, license type's or model's key, or the flag's number
        Interactions INT     NOT NULL,
        Prompts      INT     NOT NULL,
        Resources    INT     NOT NULL,   -- the resources its interactions read
        Web          INT     NOT NULL,   -- its interactions that searched the web
        CONSTRAINT PK_DashUserItemDay PRIMARY KEY (DateKey, Kind, Item, UserKey)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.UserItemDay') AND name = N'NCCI_DashUserItemDay')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashUserItemDay ON dash.UserItemDay
          (DateKey, UserKey, Kind, Item, Interactions, Prompts, Resources, Web);');

IF OBJECT_ID(N'dash.UserItemWeek', N'U') IS NULL
    CREATE TABLE dash.UserItemWeek
    (
        WeekEnding   DATE    NOT NULL,   -- bi.DimDate.WeekEnding: the Friday ending the week
        UserKey      INT     NOT NULL,
        Kind         CHAR(1) NOT NULL,
        Item         INT     NOT NULL,
        ActiveDays   TINYINT NOT NULL,   -- days of the week with an interaction in it
        Interactions INT     NOT NULL,
        Prompts      INT     NOT NULL,
        Resources    INT     NOT NULL,
        Web          INT     NOT NULL,
        CONSTRAINT PK_DashUserItemWeek PRIMARY KEY (WeekEnding, Kind, Item, UserKey)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.UserItemWeek') AND name = N'NCCI_DashUserItemWeek')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashUserItemWeek ON dash.UserItemWeek
          (WeekEnding, UserKey, Kind, Item, ActiveDays, Interactions, Prompts, Resources, Web);');

IF OBJECT_ID(N'dash.UserItemPeriod', N'U') IS NULL
    CREATE TABLE dash.UserItemPeriod
    (
        EndKey        INT      NOT NULL,   -- the period's last day
        Days          SMALLINT NOT NULL,   -- as dash.UserPeriod's: 7 to 730 days, or 0 for All data
        Kind          CHAR(1)  NOT NULL,
        Item          INT      NOT NULL,
        UserKey       INT      NOT NULL,
        ActiveDays    SMALLINT NOT NULL,   -- days with an interaction in it
        LastActiveKey INT      NOT NULL,   -- the last of them
        Interactions  INT      NOT NULL,
        Prompts       INT      NOT NULL,
        Resources     INT      NOT NULL,
        Web           INT      NOT NULL,
        /* One row per period, kind, item and person, rebuilt whole by each refresh: a columnstore, which a page reading
           one period scans in batches, and which takes a third of the space. */
        INDEX CCI_DashUserItemPeriod CLUSTERED COLUMNSTORE
    );

/*
    What the Copilot Credit estimate counts, per person and agent (the "(none)" agent too: use without an agent), per
    day and per period a page offers: interactions, those with an agent, those billed (an agent used by someone not
    licensed at the time, or in a Copilot Studio channel), billed ones that read work data or called another agent,
    resources read and messages, and whether the person was licensed at any of them. Agents costing credits, Credit
    use and License for credits counted it from bi.FactInteraction on every first visit: 12 to 28 seconds at 160
    million interactions. Kept by dash.usp_RefreshDashboard as dash.UserItemDay is.
*/
IF OBJECT_ID(N'dash.CreditUseDay', N'U') IS NULL
    CREATE TABLE dash.CreditUseDay
    (
        DateKey      INT     NOT NULL,
        UserKey      INT     NOT NULL,
        AgentKey     INT     NOT NULL,
        I            INT     NOT NULL,   -- interactions
        A            INT     NOT NULL,   -- with an agent
        B            INT     NOT NULL,   -- billed
        BW           INT     NOT NULL,   -- billed, reading work data
        BA           INT     NOT NULL,   -- billed, calling another agent
        R            BIGINT  NOT NULL,   -- resources read
        M            BIGINT  NOT NULL,   -- messages (the prompt and the answer each count)
        Lic          TINYINT NOT NULL,   -- 1 when any was made while licensed
        AnyBilled    TINYINT NOT NULL,   -- 1 when any was billed
        CONSTRAINT PK_DashCreditUseDay PRIMARY KEY (DateKey, UserKey, AgentKey)
    );
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.CreditUseDay') AND name = N'NCCI_DashCreditUseDay')
    EXEC (N'CREATE NONCLUSTERED COLUMNSTORE INDEX NCCI_DashCreditUseDay ON dash.CreditUseDay
          (DateKey, UserKey, AgentKey, I, A, B, BW, BA, R, M, Lic, AnyBilled);');

IF OBJECT_ID(N'dash.CreditUsePeriod', N'U') IS NULL
    CREATE TABLE dash.CreditUsePeriod
    (
        EndKey    INT      NOT NULL,   -- the period's last day
        Days      SMALLINT NOT NULL,   -- as dash.UserPeriod's: 7 to 730 days, or 0 for All data
        UserKey   INT      NOT NULL,
        AgentKey  INT      NOT NULL,
        I         BIGINT   NOT NULL,
        A         BIGINT   NOT NULL,
        B         BIGINT   NOT NULL,
        BW        BIGINT   NOT NULL,
        BA        BIGINT   NOT NULL,
        R         BIGINT   NOT NULL,
        M         BIGINT   NOT NULL,
        Lic       TINYINT  NOT NULL,
        AnyBilled TINYINT  NOT NULL,
        INDEX CCI_DashCreditUsePeriod CLUSTERED COLUMNSTORE
    );

/*
    Each person and each site they read labeled content from (Kind S) or were blocked at (B), with the last day they
    did and the last before the data's last day (AsOfKey): whether they reached it in a period that ends on either of
    the two days a page's period can end on is one comparison, where Oversharing hotspots and Sensitive content
    counted each site's people from every day of the period. Rebuilt whole by each refresh, from dash.ResourceDay.
*/
IF OBJECT_ID(N'dash.SitePerson', N'U') IS NULL
    CREATE TABLE dash.SitePerson
    (
        Kind    CHAR(1) NOT NULL,   -- S: labeled content read there, B: blocked there (dash.ResourceDay's Site and Blocked)
        SiteKey INT     NOT NULL,   -- bi.DimSite
        UserKey INT     NOT NULL,
        LastKey INT     NOT NULL,   -- the last day they did
        PrevKey INT     NULL,       -- the last day they did before AsOfKey; NULL when only on it
        AsOfKey INT     NOT NULL,   -- the data's last day when it was built
        /* A rowstore: loaded in parallel into a columnstore, the load's own threads deadlocked on each other. */
        CONSTRAINT PK_DashSitePerson PRIMARY KEY (Kind, SiteKey, UserKey)
    );

/*
    Each person's bi.DimUser key and whether their account is enabled, on their rows of the closure, so the people in
    a part of the organization are read from one index instead of looked up by sign-in, person by person, in
    dash.Person and bi.DimUser. Filled here once for a closure built before, and by each refresh.
*/
IF COL_LENGTH(N'dash.OrgClosure', N'DescendantKey') IS NULL
BEGIN
    ALTER TABLE dash.OrgClosure ADD DescendantKey INT NULL, DescendantEnabled BIT NULL;
    EXEC (N'UPDATE c SET DescendantKey = u.UserKey, DescendantEnabled = p.AccountEnabled
            FROM dash.OrgClosure AS c
            LEFT JOIN bi.DimUser AS u ON u.UserPrincipalName = c.DescendantUpn
            LEFT JOIN dash.Person AS p ON p.Upn = c.DescendantUpn;');
END;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dash.OrgClosure') AND name = N'IX_DashOrgClosure_Part')
    EXEC (N'CREATE INDEX IX_DashOrgClosure_Part ON dash.OrgClosure (AncestorUpn, Depth) INCLUDE (DescendantKey, DescendantEnabled);');

IF OBJECT_ID(N'dash.RefreshRun', N'U') IS NULL
    CREATE TABLE dash.RefreshRun
    (
        RunId        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashRefreshRun PRIMARY KEY,
        StartedUtc   DATETIME2(0)  NOT NULL,
        EndedUtc     DATETIME2(0)  NOT NULL,
        SinceUtc     DATETIME2(0)  NULL,       -- NULL: every day rebuilt
        FromDateKey  INT           NULL,
        People       INT           NOT NULL,
        ClosureRows  INT           NOT NULL,
        UserDayRows  INT           NOT NULL
    );
/* The latest bi.RefreshRun the rollups reflect, so the next refresh sees what bi changed since. */
IF COL_LENGTH(N'dash.RefreshRun', N'BiRunId') IS NULL
    ALTER TABLE dash.RefreshRun ADD BiRunId INT NULL;

/*
    The people a scope covers, as bi.DimUser keys: @RootUpn and everyone under
    them. The app passes the viewer's own UPN, or a manager inside their scope
    when they drill in; a whole-organization view with no drill-in does not
    call it at all. The keys are the ones the refresh wrote on the closure, read
    from one index (IX_DashOrgClosure_Part), where each was looked up in
    bi.DimUser by sign-in: 24 ms for a part of 70,000 people at 210,000, where
    the lookup took 0.7 s, and a fallback to it for rows without a key made the
    plan worse than either. The refresh writes every row's key; the bi refresh
    that adds a person runs just before it.
*/
EXEC (N'
CREATE OR ALTER FUNCTION dash.fnScopeUsers (@RootUpn NVARCHAR(256))
RETURNS TABLE
AS
RETURN
SELECT c.DescendantKey AS UserKey
FROM dash.OrgClosure AS c
WHERE c.AncestorUpn = @RootUpn AND c.DescendantKey IS NOT NULL;');

/*
    The agent inventory, from the Excel workbook tools/Import-AgentWorkbook.ps1 loads each night. One row per
    agent the workbook lists (the current agents), matched to the agent the audit log knows (AgentKey) where it can
    be. The workbook's sheets themselves are in dbo, as they come; these are what the reports read.
*/
IF OBJECT_ID(N'dash.AgentInventory', N'U') IS NULL
    CREATE TABLE dash.AgentInventory
    (
        InventoryAgentId  NVARCHAR(100)  NOT NULL CONSTRAINT PK_DashAgentInventory PRIMARY KEY,   -- the workbook's AgentId
        AgentKey          INT            NULL,           -- bi.DimAgent, when the audit log knows the agent
        AgentName         NVARCHAR(400)  NULL,
        OwnerUpn          NVARCHAR(256)  NULL,
        Environment       NVARCHAR(400)  NULL,
        SchemaName        NVARCHAR(400)  NULL,
        CreatedAt         DATETIME2(0)   NULL,
        LastPublishedAt   DATETIME2(0)   NULL,
        Channels          NVARCHAR(400)  NULL,
        ViewerUsers       INT            NULL,
        ViewerGroups      INT            NULL,
        EditorUsers       INT            NULL,
        EditorGroups      INT            NULL,
        IsShared          AS CAST(CASE WHEN ViewerUsers > 0 OR ViewerGroups > 0 THEN 1 ELSE 0 END AS BIT),
        InProduction      BIT            NOT NULL CONSTRAINT DF_DashAgentInventory_Prod DEFAULT (0),   -- listed on AgentsInProd
        LoadedUtc         DATETIME2(0)   NOT NULL CONSTRAINT DF_DashAgentInventory_Loaded DEFAULT (SYSUTCDATETIME()),
        INDEX IX_DashAgentInventory_AgentKey (AgentKey)
    );

/*
    Each month's sharing of every agent the workbook lists, so one month can be compared with a later one: the
    inventory above holds only today's. tools/Import-AgentWorkbook.ps1 replaces the month under way at each load, so a
    month holds its last load, and a month that has ended is never written again. An agent's use in a month is not kept
    here: it is counted from the audit log's totals. Agents > Agent sharing by month reads it.
*/
IF OBJECT_ID(N'dash.AgentSharingMonth', N'U') IS NULL
    CREATE TABLE dash.AgentSharingMonth
    (
        MonthStart        DATE           NOT NULL,       -- the month's first day, in the reporting time zone
        InventoryAgentId  NVARCHAR(100)  NOT NULL,       -- the workbook's AgentId
        AgentKey          INT            NULL,           -- bi.DimAgent, when the audit log knew the agent
        AgentName         NVARCHAR(400)  NULL,
        OwnerUpn          NVARCHAR(256)  NULL,
        Environment       NVARCHAR(400)  NULL,
        ViewerUsers       INT            NULL,           -- a count the workbook leaves out is NULL, not 0
        ViewerGroups      INT            NULL,
        EditorUsers       INT            NULL,
        EditorGroups      INT            NULL,
        InProduction      BIT            NOT NULL CONSTRAINT DF_DashAgentSharingMonth_Prod DEFAULT (0),
        TakenUtc          DATETIME2(0)   NOT NULL CONSTRAINT DF_DashAgentSharingMonth_Taken DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DashAgentSharingMonth PRIMARY KEY (MonthStart, InventoryAgentId)
    );

/* Connected agents: which parent agent calls which child, from the workbook's ParentChildAgent sheet. */
IF OBJECT_ID(N'dash.AgentChildLink', N'U') IS NULL
    CREATE TABLE dash.AgentChildLink
    (
        LinkId                  INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashAgentChildLink PRIMARY KEY,
        ChildAgentName          NVARCHAR(400)  NOT NULL,
        ParentInventoryAgentId  NVARCHAR(100)  NULL,
        ParentAgentName         NVARCHAR(400)  NULL,
        ParentAgentKey          INT            NULL,     -- bi.DimAgent, through the parent's inventory row
        RelationshipType        NVARCHAR(200)  NULL,
        IsValid                 BIT            NULL
    );

/* Which child it is. A name alone is not: Copilot Studio calls a new child agent "Agent", in every parent. A
   child agent lives inside its parent (its own component id); a connected agent is an agent of its own, which several
   parents can call (its environment and schema name, and its row in the inventory where it has one). */
IF COL_LENGTH(N'dash.AgentChildLink', N'ChildKey') IS NULL ALTER TABLE dash.AgentChildLink ADD ChildKey NVARCHAR(450) NULL;
IF COL_LENGTH(N'dash.AgentChildLink', N'ChildKind') IS NULL ALTER TABLE dash.AgentChildLink ADD ChildKind NVARCHAR(20) NULL;   -- Child, Connected
IF COL_LENGTH(N'dash.AgentChildLink', N'ChildInventoryAgentId') IS NULL ALTER TABLE dash.AgentChildLink ADD ChildInventoryAgentId NVARCHAR(100) NULL;
IF COL_LENGTH(N'dash.AgentChildLink', N'ParentEnvironment') IS NULL ALTER TABLE dash.AgentChildLink ADD ParentEnvironment NVARCHAR(400) NULL;

/* The settings the agent checks compare with the agents' use, and whether an agent runs on its own. An agent
   with triggers or flows (an autonomous agent) can work with nobody chatting to it, so no interaction is not "unused". */
IF COL_LENGTH(N'dash.AgentInventory', N'EnvironmentSku') IS NULL ALTER TABLE dash.AgentInventory ADD EnvironmentSku NVARCHAR(100) NULL;
IF COL_LENGTH(N'dash.AgentInventory', N'Authentication') IS NULL ALTER TABLE dash.AgentInventory ADD Authentication NVARCHAR(200) NULL;
IF COL_LENGTH(N'dash.AgentInventory', N'IsQuarantined') IS NULL ALTER TABLE dash.AgentInventory ADD IsQuarantined BIT NULL;
IF COL_LENGTH(N'dash.AgentInventory', N'IsWebSearchEnabled') IS NULL ALTER TABLE dash.AgentInventory ADD IsWebSearchEnabled BIT NULL;
IF COL_LENGTH(N'dash.AgentInventory', N'IsAutonomous') IS NULL
    ALTER TABLE dash.AgentInventory ADD IsAutonomous BIT NOT NULL CONSTRAINT DF_DashAgentInventory_Autonomous DEFAULT (0);

/* Shared, as the dashboard's pages mean it: 1 when anyone, a person or a group, can view or edit the agent; 0 when the
   workbook counts none; NULL where it does not record the viewers, so unknown is never read as not shared. IsShared
   above counts viewers alone and is 0 for unknown: reports built on it keep reading it, unchanged. */
IF COL_LENGTH(N'dash.AgentInventory', N'IsSharedWithAnyone') IS NULL
    ALTER TABLE dash.AgentInventory ADD IsSharedWithAnyone AS CAST(CASE WHEN ViewerUsers > 0 OR ViewerGroups > 0 OR EditorUsers > 0 OR EditorGroups > 0 THEN 1
                                                                        WHEN ViewerUsers IS NOT NULL AND ViewerGroups IS NOT NULL THEN 0 END AS BIT);

/* Each workbook load, for Admin > Health: when, which file, and what reached the tables. */
IF OBJECT_ID(N'dash.AgentInventoryRun', N'U') IS NULL
    CREATE TABLE dash.AgentInventoryRun
    (
        RunId           INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashAgentInventoryRun PRIMARY KEY,
        StartedUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashAgentInventoryRun_Started DEFAULT (SYSUTCDATETIME()),
        EndedUtc        DATETIME2(0)    NULL,
        Source          NVARCHAR(800)   NULL,            -- the file, and where it came from
        FileCreatedUtc  DATETIME2(0)    NULL,
        InventoryRows   INT             NULL,
        ProductionRows  INT             NULL,
        ChildLinkRows   INT             NULL,
        Matched         INT             NULL,            -- inventory agents the audit log knows
        Status          NVARCHAR(20)    NOT NULL CONSTRAINT DF_DashAgentInventoryRun_Status DEFAULT (N'Running'),
        Message         NVARCHAR(2000)  NULL
    );

/* The users' AD domain set on Admin > Directory quality, for the Governance Workbench's seat read: it reads the seat
   groups from AD in that domain. A view of the one row, so the worker's account is given this and not dash.Setting. */
EXEC (N'
CREATE OR ALTER VIEW dash.WorkbenchDirectory
AS
SELECT NULLIF(LTRIM(RTRIM(s.Value)), N'''') AS Domain
FROM dash.Setting AS s
WHERE s.Name = ''DirectoryDomain'';');

/* Agents with their friendly names: the agent workbook's first, as the list of the current agents; then one set
   by hand in Admin, for an agent the workbook does not name (one since deleted); then the audit log's. */
EXEC (N'
CREATE OR ALTER VIEW dash.Agent
AS
SELECT a.AgentKey, a.AgentId, a.AgentSource,
       COALESCE(NULLIF(inv.AgentName, N''''), al.FriendlyName, a.AgentName, a.AgentId) AS AgentName,
       a.AgentName AS AuditName, COALESCE(inv.OwnerUpn, al.Owner) AS Owner,
       COALESCE(CAST(fd.[Date] AS DATETIME2(0)), a.FirstSeenUtc) AS FirstSeenUtc,   -- first used, in the reporting zone
       inv.InventoryAgentId, CAST(ISNULL(inv.IsShared, 0) AS BIT) AS IsShared, CAST(ISNULL(inv.InProduction, 0) AS BIT) AS InProduction,
       /* Shared with anyone, to view or to edit; NULL for an agent the workbook does not list or whose viewers it does not record. */
       inv.IsSharedWithAnyone
FROM bi.DimAgent AS a
LEFT JOIN dash.AgentAlias AS al ON al.AgentKey = a.AgentKey
LEFT JOIN dash.AgentUse AS u ON u.AgentKey = a.AgentKey
LEFT JOIN bi.DimDate AS fd ON fd.DateKey = u.FirstDateKey
OUTER APPLY (SELECT TOP (1) i.InventoryAgentId, i.AgentName, i.OwnerUpn, i.IsShared, i.InProduction, i.IsSharedWithAnyone
             FROM dash.AgentInventory AS i WHERE i.AgentKey = a.AgentKey
             ORDER BY i.InProduction DESC, i.LastPublishedAt DESC, i.InventoryAgentId) AS inv
/* 2.6.3: an agent the audit log names two ways is one agent here, under the identity its interactions are kept with. */
WHERE a.MergedIntoKey IS NULL;');

/*
    The totals of resources read, for Sensitive content, Access to labeled content, Oversharing hotspots, Labeled
    content by unit and Usage by license. Those pages counted bi.FactAccessedResource (280 million rows at 160 million
    interactions) or dash.ResourceDay on every first visit: 5 to 13 seconds a page. Kept by dash.usp_RefreshResourceTotals,
    which dash.usp_RefreshDashboard calls; it records the two days its period totals end on in the setting
    DashResourceTotalsEnds, cleared while it rebuilds them, and the pages count the old way until it is set.

      dash.ReadMix          each combination of resource type, sensitivity label, file type and blocked, numbered: a
                            person's reads are counted per combination (a few dozen), not per four columns.
      dash.ReadMixPeriod    each person's resources read of each combination, over each period a page offers, ending on
                            the last day with data and the day before (EndKey): one column per period.
      dash.ResourceItem     each label id and site dash.ResourceDay names, numbered.
      dash.ResourcePeriod   dash.ResourceDay summed per person over each period, as dash.ReadMixPeriod: per label (L),
                            labeled site (S) and blocked site (B), and all labels (A, with the days) and all blocked
                            sites (X) together.
      dash.SiteReader       each person and each site they read anything from, with their last two days there: whether
                            they reached a site in a period ending on either of the two last days is one comparison.
      dash.SessionSpan      the conversations (bi.FactSession) as a columnstore: the row store is read whole for any
                            period, a columnstore only for the period's days and columns.
      dash.SessionPeriod    each person's minutes and conversations in each app, over each period, as dash.ReadMixPeriod.
*/
IF OBJECT_ID(N'dash.ReadMix', N'U') IS NULL
    CREATE TABLE dash.ReadMix
    (
        MixKey              INT NOT NULL CONSTRAINT PK_DashReadMix PRIMARY KEY,
        ResourceTypeKey     INT NOT NULL,   -- bi.DimResourceType
        SensitivityLabelKey INT NOT NULL,   -- bi.DimSensitivityLabel; 1 is no label
        FileTypeKey         INT NOT NULL,   -- bi.DimFileType
        IsBlocked           BIT NOT NULL,
        CONSTRAINT UQ_DashReadMix UNIQUE (ResourceTypeKey, SensitivityLabelKey, FileTypeKey, IsBlocked)
    );

IF OBJECT_ID(N'dash.ReadMixPeriod', N'U') IS NULL
    CREATE TABLE dash.ReadMixPeriod
    (
        EndKey   INT NOT NULL,   -- the periods' last day
        UserKey  INT NOT NULL,
        MixKey   INT NOT NULL,   -- dash.ReadMix
        Reads7   INT NOT NULL,   -- resources read in the 7 days to EndKey
        Reads14  INT NOT NULL,
        Reads30  INT NOT NULL,
        Reads90  INT NOT NULL,
        Reads180 INT NOT NULL,
        Reads365 INT NOT NULL,
        Reads730 INT NOT NULL,
        ReadsAll INT NOT NULL,   -- from the first day with data
        INDEX CCI_DashReadMixPeriod CLUSTERED COLUMNSTORE
    );

IF OBJECT_ID(N'dash.ResourceItem', N'U') IS NULL
    CREATE TABLE dash.ResourceItem
    (
        ItemKey INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashResourceItem PRIMARY KEY,
        Kind    VARCHAR(8)    NOT NULL,   -- dash.ResourceDay's: Label, Site or Blocked
        Item    NVARCHAR(400) NOT NULL,   -- the label id or the site, as dash.ResourceDay has it
        CONSTRAINT UQ_DashResourceItem UNIQUE (Kind, Item)
    );

IF OBJECT_ID(N'dash.ResourcePeriod', N'U') IS NULL
    CREATE TABLE dash.ResourcePeriod
    (
        EndKey  INT      NOT NULL,   -- the periods' last day
        Kind    CHAR(1)  NOT NULL,   -- L a label, S a labeled site, B a blocked site, A all labels, X all blocked sites
        ItemKey INT      NOT NULL,   -- dash.ResourceItem; 0 for A and X
        UserKey INT      NOT NULL,
        N7      INT      NOT NULL,   -- dash.ResourceDay's interactions in the 7 days to EndKey
        N14     INT      NOT NULL,
        N30     INT      NOT NULL,
        N90     INT      NOT NULL,
        N180    INT      NOT NULL,
        N365    INT      NOT NULL,
        N730    INT      NOT NULL,
        NAll    INT      NOT NULL,
        D7      SMALLINT NOT NULL,   -- A only: the days with labeled content in them; 0 for the other kinds
        D14     SMALLINT NOT NULL,
        D30     SMALLINT NOT NULL,
        D90     SMALLINT NOT NULL,
        D180    SMALLINT NOT NULL,
        D365    SMALLINT NOT NULL,
        D730    SMALLINT NOT NULL,
        DAll    SMALLINT NOT NULL,
        INDEX CCI_DashResourcePeriod CLUSTERED COLUMNSTORE
    );

IF OBJECT_ID(N'dash.SiteReader', N'U') IS NULL
    CREATE TABLE dash.SiteReader
    (
        SiteKey INT NOT NULL,   -- bi.DimSite, never the "(none)" site
        UserKey INT NOT NULL,
        LastKey INT NOT NULL,   -- the last day they read from it
        PrevKey INT NULL,       -- the last day before that; NULL when there is none
        INDEX CCI_DashSiteReader CLUSTERED COLUMNSTORE
    );

IF OBJECT_ID(N'dash.SessionSpan', N'U') IS NULL
    CREATE TABLE dash.SessionSpan
    (
        SessionKey   BIGINT         NOT NULL,
        DateKey      INT            NOT NULL,
        UserKey      INT            NOT NULL,
        AppKey       INT            NOT NULL,   -- the first prompt's app
        SessionStart DATETIME2(0)   NOT NULL,
        SpanMinutes  DECIMAL(12, 2) NOT NULL,
        PromptCount  INT            NOT NULL,
        INDEX CCI_DashSessionSpan CLUSTERED COLUMNSTORE
    );

IF OBJECT_ID(N'dash.SessionPeriod', N'U') IS NULL
    CREATE TABLE dash.SessionPeriod
    (
        EndKey  INT NOT NULL,   -- the periods' last day
        UserKey INT NOT NULL,
        AppKey  INT NOT NULL,   -- the first prompt's app
        /* Per period (7 to 730 days to EndKey, All from the first day with data): the minutes of the conversations, those
           of more than one prompt (with minutes) and all of them. */
        Minutes7 DECIMAL(14, 2) NOT NULL,
        Minutes14 DECIMAL(14, 2) NOT NULL,
        Minutes30 DECIMAL(14, 2) NOT NULL,
        Minutes90 DECIMAL(14, 2) NOT NULL,
        Minutes180 DECIMAL(14, 2) NOT NULL,
        Minutes365 DECIMAL(14, 2) NOT NULL,
        Minutes730 DECIMAL(14, 2) NOT NULL,
        MinutesAll DECIMAL(14, 2) NOT NULL,
        Spanned7 INT NOT NULL,
        Spanned14 INT NOT NULL,
        Spanned30 INT NOT NULL,
        Spanned90 INT NOT NULL,
        Spanned180 INT NOT NULL,
        Spanned365 INT NOT NULL,
        Spanned730 INT NOT NULL,
        SpannedAll INT NOT NULL,
        Sessions7 INT NOT NULL,
        Sessions14 INT NOT NULL,
        Sessions30 INT NOT NULL,
        Sessions90 INT NOT NULL,
        Sessions180 INT NOT NULL,
        Sessions365 INT NOT NULL,
        Sessions730 INT NOT NULL,
        SessionsAll INT NOT NULL,
        INDEX CCI_DashSessionPeriod CLUSTERED COLUMNSTORE
    );

/* ---- Success stories ------------------------------------------------------------------------------------------------
   What people say Copilot did for them, in their own words, for the weekly report's "In their words". Anyone signed in
   enters one; the Stories role approves or declines it, and ticks the approved ones the next report quotes. A story only
   moves forward: Entered, then Approved, then Sent; Declined and Withdrawn end it. Editing never changes its status.
   Deleting hides it (Deleted); only a full administrator purges one for good. Each send is a row of SuccessStorySend. */
IF OBJECT_ID(N'dash.SuccessStory', N'U') IS NULL
    CREATE TABLE dash.SuccessStory
    (
        StoryId         INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashSuccessStory PRIMARY KEY,
        Quote           NVARCHAR(2000)  NOT NULL,
        App             NVARCHAR(200)   NULL,       -- the app or agent it was in
        UseCase         NVARCHAR(200)   NULL,
        MinutesSaved    INT             NULL,       -- a week, as the person put it
        Upn             NVARCHAR(256)   NOT NULL,   -- whose story: the person who entered it
        DisplayName     NVARCHAR(256)   NULL,       -- their name as it was when entered
        Unit            NVARCHAR(256)   NULL,       -- their department as it was when entered
        MayName         BIT             NOT NULL CONSTRAINT DF_DashSuccessStory_MayName DEFAULT (0),
        Status          VARCHAR(12)     NOT NULL CONSTRAINT DF_DashSuccessStory_Status DEFAULT ('Entered')
                        CONSTRAINT CK_DashSuccessStory_Status CHECK (Status IN ('Entered', 'Approved', 'Sent', 'Declined', 'Withdrawn')),
        DeclineReason   NVARCHAR(400)   NULL,
        IncludeNext     BIT             NOT NULL CONSTRAINT DF_DashSuccessStory_Include DEFAULT (0),
        EnteredUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashSuccessStory_Entered DEFAULT (SYSUTCDATETIME()),
        UpdatedBy       NVARCHAR(256)   NULL,
        UpdatedUtc      DATETIME2(0)    NULL,
        ApprovedBy      NVARCHAR(256)   NULL,
        ApprovedUtc     DATETIME2(0)    NULL,
        EditedAfterSent BIT             NOT NULL CONSTRAINT DF_DashSuccessStory_EditedSent DEFAULT (0),
        Deleted         BIT             NOT NULL CONSTRAINT DF_DashSuccessStory_Deleted DEFAULT (0),
        DeletedBy       NVARCHAR(256)   NULL,
        DeletedUtc      DATETIME2(0)    NULL,
        INDEX IX_DashSuccessStory_Status NONCLUSTERED (Status, IncludeNext, Deleted)
    );
IF OBJECT_ID(N'dash.SuccessStorySend', N'U') IS NULL
    CREATE TABLE dash.SuccessStorySend
    (
        StoryId  INT          NOT NULL CONSTRAINT FK_DashSuccessStorySend_Story REFERENCES dash.SuccessStory (StoryId) ON DELETE CASCADE,
        SentWeek DATE         NOT NULL,   -- the Friday that ends the week the report covered
        SentUtc  DATETIME2(0) NOT NULL CONSTRAINT DF_DashSuccessStorySend_Sent DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DashSuccessStorySend PRIMARY KEY (StoryId, SentWeek)
    );
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'StoriesPerReport')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'StoriesPerReport', N'3', N'The most success stories the weekly report quotes, oldest approved first (0 leaves them out).', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'PtuLowUtilizationPercent')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'PtuLowUtilizationPercent', N'50', N'AI platforms: a provisioned (PTU) Foundry deployment using less than this percentage of its reserved capacity on average is flagged as under-used.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'ModelRetirementWarnDays')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'ModelRetirementWarnDays', N'90', N'AI platforms: a Foundry deployment whose model retires within this many days is flagged as retiring soon.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'WeeklyReportSavings')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'WeeklyReportSavings', N'1', N'Not used: it turned the money lines of the weekly report on or off, and the report has none now.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'StoriesReminderTo')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'StoriesReminderTo', N'', N'Where the reminder goes the day before the weekly report, when stories wait for review or none is ticked: addresses separated by ; (empty: no reminder).', N'install');
/* ---- Report subscriptions -------------------------------------------------------------------------------------------
   A report by email, on a schedule the person sets for themselves: the report's headline figures and charts, never its
   lists, built at each send under the person's access as it is then. Daily (weekdays) for periods up to 30 days; weekly
   or monthly for any period. Sent to the person's own address from the directory, at the time they chose in the
   dashboard's time zone. Each send claims a row of ReportSubscriptionSend first, so several web servers send it once.
   Not the digests administrators set up for a list of recipients (dash.Subscription). */
IF OBJECT_ID(N'dash.ReportSubscription', N'U') IS NULL
    CREATE TABLE dash.ReportSubscription
    (
        SubscriptionId  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashReportSubscription PRIMARY KEY,
        Upn             NVARCHAR(256)   NOT NULL,   -- whose: the email goes to them, built under their access
        SignInName      NVARCHAR(256)   NOT NULL,   -- the account they subscribed with, for grants made to the account
        SignedInWith    VARCHAR(10)     NOT NULL CONSTRAINT DF_DashReportSubscription_With DEFAULT ('Windows'),
        Path            NVARCHAR(200)   NOT NULL,   -- the report's address
        Title           NVARCHAR(200)   NOT NULL,   -- its title when subscribed
        Query           NVARCHAR(1000)  NULL,       -- its filters (team, department...), the period apart
        Days            INT             NOT NULL,   -- the period: 7 to 730 days, or 0 for all the data
        Frequency       VARCHAR(10)     NOT NULL
                        CONSTRAINT CK_DashReportSubscription_Frequency CHECK (Frequency IN ('Daily', 'Weekly', 'Monthly')),
        DayOfWeek       TINYINT         NULL,       -- weekly: 0 Sunday to 6 Saturday
        DayOfMonth      TINYINT         NULL,       -- monthly: 1 to 28
        SendTime        TIME(0)         NOT NULL,   -- in the dashboard's time zone
        Paused          BIT             NOT NULL CONSTRAINT DF_DashReportSubscription_Paused DEFAULT (0),
        PausedReason    NVARCHAR(400)   NULL,
        NextDueUtc      DATETIME2(0)    NULL,
        LastSentUtc     DATETIME2(0)    NULL,
        LastStatus      NVARCHAR(400)   NULL,
        CreatedUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashReportSubscription_Created DEFAULT (SYSUTCDATETIME()),
        UpdatedUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashReportSubscription_Updated DEFAULT (SYSUTCDATETIME()),
        UpdatedBy       NVARCHAR(256)   NULL,
        Deleted         BIT             NOT NULL CONSTRAINT DF_DashReportSubscription_Deleted DEFAULT (0),
        INDEX IX_DashReportSubscription_Upn NONCLUSTERED (Upn, Deleted),
        INDEX IX_DashReportSubscription_Due NONCLUSTERED (NextDueUtc, Paused, Deleted)
    );
IF OBJECT_ID(N'dash.ReportSubscriptionSend', N'U') IS NULL
    CREATE TABLE dash.ReportSubscriptionSend
    (
        SendId          BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashReportSubscriptionSend PRIMARY KEY,
        SubscriptionId  INT             NOT NULL CONSTRAINT FK_DashReportSubscriptionSend_Sub REFERENCES dash.ReportSubscription (SubscriptionId) ON DELETE CASCADE,
        DueUtc          DATETIME2(0)    NOT NULL,   -- the send this is: claimed once, whichever web server takes it
        ClaimedUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashReportSubscriptionSend_Claimed DEFAULT (SYSUTCDATETIME()),
        Server          NVARCHAR(128)   NULL,
        Status          VARCHAR(12)     NOT NULL CONSTRAINT DF_DashReportSubscriptionSend_Status DEFAULT ('Claimed')
                        CONSTRAINT CK_DashReportSubscriptionSend_Status CHECK (Status IN ('Claimed', 'Sent', 'Failed', 'Skipped', 'Paused', 'Missed')),
        Detail          NVARCHAR(1000)  NULL,
        Figures         INT             NULL,
        Charts          INT             NULL,
        EndedUtc        DATETIME2(0)    NULL,
        CONSTRAINT UQ_DashReportSubscriptionSend_Due UNIQUE (SubscriptionId, DueUtc)
    );
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'ReportSubscriptions')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'ReportSubscriptions', N'1', N'Whether people may subscribe to reports by email (1) or not (0). Off pauses every send; nothing is deleted.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'SubscriptionsPerPerson')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'SubscriptionsPerPerson', N'20', N'The most report subscriptions one person may have (1 to 100).', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'SubscriptionEarliest')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'SubscriptionEarliest', N'07:30', N'The earliest time a report subscription may be sent, in the dashboard''s time zone (HH:mm, on the hour or half hour): after the morning pre-cache.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'SubscriptionWaitUntil')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'SubscriptionWaitUntil', N'12:00', N'When the night''s refresh has not ended by a subscription''s time, it waits for it until this time (HH:mm), then goes with a note giving the newest data''s date.', N'install');

/* ---- Views of a leader's organization ---------------------------------------------------------------------------------
   A leader lets one of their own people see their organization on Leadership's My people's usage, My people's agents and
   Person details, as they see it there (GivenAs Leader); an administrator gives the same view of any leader's organization
   to anyone, with a reason (GivenAs Admin). Pages only: never by email, never the leader's other sections, never passed on.
   Every view ends at most 90 days after it is given or last renewed (EndsUtc); ending one early sets EndedUtc. Rows are
   never deleted: the table is the history, and every grant, renewal, end and page viewed is in dash.AuditLog too.
     LeaderSignIn  the account the leader gave it from, so a grant made to that account counts for the leader, as a
                   report subscription keeps its SignInName (null for an administrator's view). */
IF OBJECT_ID(N'dash.OrgDelegation', N'U') IS NULL
    CREATE TABLE dash.OrgDelegation
    (
        DelegationId  INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DashOrgDelegation PRIMARY KEY,
        LeaderUpn     NVARCHAR(256)   NOT NULL,   -- whose organization is shown
        DelegateUpn   NVARCHAR(256)   NOT NULL,   -- who may see it
        GivenByUpn    NVARCHAR(256)   NOT NULL,   -- who gave it: the leader, or the administrator
        GivenAs       VARCHAR(10)     NOT NULL CONSTRAINT CK_DashOrgDelegation_GivenAs CHECK (GivenAs IN ('Leader', 'Admin')),
        LeaderSignIn  NVARCHAR(256)   NULL,
        Reason        NVARCHAR(400)   NULL,       -- an administrator's reason (required for Admin)
        GivenUtc      DATETIME2(0)    NOT NULL CONSTRAINT DF_DashOrgDelegation_Given DEFAULT (SYSUTCDATETIME()),
        EndsUtc       DATETIME2(0)    NOT NULL,
        RenewedUtc    DATETIME2(0)    NULL,
        RenewedByUpn  NVARCHAR(256)   NULL,
        EndedUtc      DATETIME2(0)    NULL,
        EndedByUpn    NVARCHAR(256)   NULL,
        CONSTRAINT CK_DashOrgDelegation_Ends CHECK (EndsUtc > GivenUtc AND EndsUtc <= DATEADD(DAY, 90, ISNULL(RenewedUtc, GivenUtc))),
        CONSTRAINT CK_DashOrgDelegation_Reason CHECK (GivenAs <> 'Admin' OR (Reason IS NOT NULL AND LEN(Reason) > 0)),
        INDEX IX_DashOrgDelegation_Delegate NONCLUSTERED (DelegateUpn, LeaderUpn) INCLUDE (GivenAs, EndsUtc, EndedUtc),
        INDEX IX_DashOrgDelegation_Leader NONCLUSTERED (LeaderUpn) INCLUDE (DelegateUpn, GivenAs, EndsUtc, EndedUtc)
    );

/* ---- What readers tell the glossary's owner ----------------------------------------------------------------------------
   The glossary (docs\glossary.json and the files beside it, built into the dashboard) explains each term, metric and data
   source once. Anyone signed in may say whether an entry's meaning was clear and ask a question or suggest a change, from
   the entry in "Terms on this page" or on the Glossary page; a Glossary manager (the Center of Excellence) answers on
   the Glossary review page. Nobody changes a definition in the dashboard: a manager proposes a new wording
   (dash.GlossaryProposal), another approves it, and the approved changes are made in the product's files in a release.
   Rows are never deleted by the dashboard.
     Subject   what the entry is: Term, Metric or Source (a data source)
     EntryKey  its key in the glossary's files
     PagePath  the page the person was reading when they sent it
     Status    New, Proposed (a change is proposed in answer), Approved (the change is approved), Rejected, Answered or
               Done (changed in the release named); the sender sees it, with the Reply, on the Glossary page
     ProposalId the proposed change that answers it, if any */
IF OBJECT_ID(N'dash.GlossaryFeedback', N'U') IS NULL
    CREATE TABLE dash.GlossaryFeedback
    (
        FeedbackId       INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashGlossaryFeedback PRIMARY KEY,
        Subject          VARCHAR(8)      NOT NULL CONSTRAINT DF_DashGlossaryFeedback_Subject DEFAULT ('Term')
                                         CONSTRAINT CK_DashGlossaryFeedback_Subject CHECK (Subject IN ('Term', 'Metric', 'Source')),
        EntryKey         NVARCHAR(80)    NOT NULL,
        Kind             VARCHAR(12)     NOT NULL CONSTRAINT CK_DashGlossaryFeedback_Kind CHECK (Kind IN ('Question', 'Definition', 'Explanation', 'Example')),
        Text             NVARCHAR(2000)  NOT NULL,
        PagePath         NVARCHAR(400)   NULL,
        Upn              NVARCHAR(256)   NOT NULL,
        CreatedUtc       DATETIME2(0)    NOT NULL CONSTRAINT DF_DashGlossaryFeedback_Created DEFAULT (SYSUTCDATETIME()),
        Status           VARCHAR(12)     NOT NULL CONSTRAINT DF_DashGlossaryFeedback_Status DEFAULT ('New')
                                         CONSTRAINT CK_DashGlossaryFeedback_Status CHECK (Status IN ('New', 'Proposed', 'Approved', 'Rejected', 'Answered', 'Done')),
        Reply            NVARCHAR(2000)  NULL,
        ReviewedBy       NVARCHAR(256)   NULL,
        ReviewedUtc      DATETIME2(0)    NULL,
        ChangedInRelease NVARCHAR(20)    NULL,
        ProposalId       INT             NULL,
        INDEX IX_DashGlossaryFeedback_Status NONCLUSTERED (Status, CreatedUtc),
        INDEX IX_DashGlossaryFeedback_Upn NONCLUSTERED (Upn, CreatedUtc),
        INDEX IX_DashGlossaryFeedback_Entry NONCLUSTERED (Subject, EntryKey) INCLUDE (Status)
    );

/* Whether an entry's meaning was clear: one vote a person an entry (Useful, NotUseful or Vague), changed or taken back by
   voting again. The Glossary review page shows the counts only, never who voted. */
IF OBJECT_ID(N'dash.GlossaryRating', N'U') IS NULL
    CREATE TABLE dash.GlossaryRating
    (
        Subject     VARCHAR(8)     NOT NULL CONSTRAINT DF_DashGlossaryRating_Subject DEFAULT ('Term')
                                   CONSTRAINT CK_DashGlossaryRating_Subject CHECK (Subject IN ('Term', 'Metric', 'Source')),
        EntryKey    NVARCHAR(80)   NOT NULL,
        Upn         NVARCHAR(256)  NOT NULL,
        Rating      VARCHAR(10)    NOT NULL CONSTRAINT CK_DashGlossaryRating_Rating CHECK (Rating IN ('Useful', 'NotUseful', 'Vague')),
        UpdatedUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_DashGlossaryRating_Updated DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DashGlossaryRating PRIMARY KEY (Subject, EntryKey, Upn),
        INDEX IX_DashGlossaryRating_Upn NONCLUSTERED (Upn)
    );

/* A new wording for one field of a glossary entry, proposed by a Glossary manager (or approved as a reader suggested
   it), then approved or rejected by a Glossary manager. Nobody changes a definition in the dashboard: an approved
   proposal is listed under Approved changes, downloaded for the next release, made in the product's files, and marked
   Done in the release that carries it. The readers' questions and suggestions it answers name it (GlossaryFeedback.ProposalId).
     Field     Short, More, Examples or Status for a term; Short, Calculation, Counted, Days, Examples or Status for a
               metric; Short, Captured, From, Refresh, History, Detail, Kept or Limits for a data source
     Proposed  the new text (Examples: one a line; Status: agreed or proposed)
     NowText   the product's text when it was proposed
     Status    Proposed, Approved, Rejected or Done */
IF OBJECT_ID(N'dash.GlossaryProposal', N'U') IS NULL
    CREATE TABLE dash.GlossaryProposal
    (
        ProposalId     INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashGlossaryProposal PRIMARY KEY,
        Subject        VARCHAR(8)      NOT NULL CONSTRAINT CK_DashGlossaryProposal_Subject CHECK (Subject IN ('Term', 'Metric', 'Source')),
        EntryKey       NVARCHAR(80)    NOT NULL,
        Field          VARCHAR(12)     NOT NULL CONSTRAINT CK_DashGlossaryProposal_Field CHECK (Field IN ('Short', 'More', 'Examples', 'Status', 'Calculation', 'Counted', 'Days', 'Captured', 'From', 'Refresh', 'History', 'Detail', 'Kept', 'Limits')),
        Proposed       NVARCHAR(4000)  NOT NULL,
        NowText        NVARCHAR(4000)  NULL,
        Why            NVARCHAR(2000)  NOT NULL,
        Status         VARCHAR(10)     NOT NULL CONSTRAINT DF_DashGlossaryProposal_Status DEFAULT ('Proposed')
                                       CONSTRAINT CK_DashGlossaryProposal_Status CHECK (Status IN ('Proposed', 'Approved', 'Rejected', 'Done')),
        ProposedBy     NVARCHAR(256)   NOT NULL,
        ProposedUtc    DATETIME2(0)    NOT NULL CONSTRAINT DF_DashGlossaryProposal_Proposed DEFAULT (SYSUTCDATETIME()),
        DecidedBy      NVARCHAR(256)   NULL,
        DecidedUtc     DATETIME2(0)    NULL,
        Reason         NVARCHAR(2000)  NULL,
        DoneInRelease  NVARCHAR(20)    NULL,
        DoneBy         NVARCHAR(256)   NULL,
        DoneUtc        DATETIME2(0)    NULL,
        INDEX IX_DashGlossaryProposal_Status NONCLUSTERED (Status, ProposedUtc),
        INDEX IX_DashGlossaryProposal_Entry NONCLUSTERED (Subject, EntryKey)
    );

/*
    Copilot Studio personal (developer) environments: who has one, from the list the platform team keeps (a SharePoint
    list: a sign-in per row, the request's status, the environment's ID). Read each night by
    tools\Import-StudioEnvironments.ps1 where the settings name the list, or uploaded as the list's CSV export on the
    Workbench's Seat groups page. Each load replaces the list whole; dash.StudioEnvironmentLoad keeps every load. A
    person with an environment is a Copilot Studio maker on a line of business's seats page.
*/
IF OBJECT_ID(N'dash.StudioEnvironment', N'U') IS NULL
    CREATE TABLE dash.StudioEnvironment
    (
        UserPrincipalName NVARCHAR(256)  NOT NULL CONSTRAINT PK_DashStudioEnvironment PRIMARY KEY,
        EnvironmentId     NVARCHAR(100)  NULL,   -- empty while the request is not done
        RequestStatus     NVARCHAR(100)  NULL,
        Attested          BIT            NULL,
        RequestedUtc      DATETIME2(0)   NULL
    );
IF OBJECT_ID(N'dash.StudioEnvironmentLoad', N'U') IS NULL
    CREATE TABLE dash.StudioEnvironmentLoad
    (
        LoadId          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashStudioEnvironmentLoad PRIMARY KEY,
        LoadedUtc       DATETIME2(0)   NOT NULL CONSTRAINT DF_DashStudioEnvironmentLoad_Loaded DEFAULT (SYSUTCDATETIME()),
        Source          NVARCHAR(20)   NOT NULL,   -- SharePoint (the nightly read) or Upload (the CSV export)
        LoadedBy        NVARCHAR(256)  NULL,
        FileName        NVARCHAR(260)  NULL,
        RowsRead        INT            NOT NULL,
        WithEnvironment INT            NOT NULL,
        RowsSkipped     INT            NOT NULL
    );

/*
    The agent onboarding tracker: the list the center of excellence keeps of the agents it onboards (a SharePoint
    list: an agent per row, who answers for it, where its onboarding stands, the reviews it went through, its value).
    Read each night by tools\Import-AgentTracker.ps1 where the settings name the list. Each load replaces the list
    whole; dash.AgentTrackerLoad keeps every load. The list's columns are found by the display names
    dash.AgentTrackerColumn maps each field to (Admin > Agent tracker); a column the list does not have stays empty. The
    list stays the place people edit: nothing here is written by a page.

    Onboarding copies an agent from one environment to the next (a personal one, development, the production one), and
    each copy has an ID of its own. So a row links to several agents: dash.AgentTrackerAgent has one line for each
    copy the load found, by the IDs the list gives and by the agent's name in the other environments. The row's own
    InventoryAgentId is the copy that counts: the one in a production environment (AgentTrackerProductionEnvironments)
    where there is one.
*/
IF OBJECT_ID(N'dash.AgentTracker', N'U') IS NULL
    CREATE TABLE dash.AgentTracker
    (
        ItemId              INT            NOT NULL CONSTRAINT PK_DashAgentTracker PRIMARY KEY,   -- the list item's ID
        AgentName           NVARCHAR(400)  NULL,
        TrackerAgentId      NVARCHAR(2000) NULL,   -- the agent IDs as the list gives them (one for each copy): the link to dash.AgentInventory
        Environment         NVARCHAR(400)  NULL,
        TechnicalOwner      NVARCHAR(256)  NULL,
        BusinessOwner       NVARCHAR(256)  NULL,
        BusinessArea        NVARCHAR(200)  NULL,
        UseCase             NVARCHAR(2000) NULL,
        Category            NVARCHAR(200)  NULL,
        LifecycleStage      NVARCHAR(100)  NULL,
        Wave                NVARCHAR(100)  NULL,
        AssignedTo          NVARCHAR(256)  NULL,
        SharedUsers         INT            NULL,   -- as the list says; the inventory has the count of the day
        QualifiedIntakeDate DATE           NULL,
        ProductionDate      DATE           NULL,
        ExpectedHours       DECIMAL(19, 2) NULL,   -- hours a year the agent is expected to give back
        ValueMeasure        NVARCHAR(400)  NULL,   -- how the value will be measured
        ValidatedHours      DECIMAL(19, 2) NULL,   -- hours a year the business confirmed
        ValidatedAmount     DECIMAL(19, 2) NULL,   -- the financial benefit the business confirmed
        BenefitType         NVARCHAR(100)  NULL,
        ValidatedBy         NVARCHAR(256)  NULL,
        ValidatedDate       DATE           NULL,
        ReusedAsset         NVARCHAR(400)  NULL,   -- the approved asset the agent was built from, where it was
        EstimatedBuildHours DECIMAL(19, 2) NULL,   -- what a new build would have taken
        ActualBuildHours    DECIMAL(19, 2) NULL,   -- what the build took
        LastReviewDate      DATE           NULL,
        NextReviewDate      DATE           NULL,
        NextAction          NVARCHAR(200)  NULL,
        ActionOwner         NVARCHAR(256)  NULL,
        DueDate             DATE           NULL,
        GovernanceStatus    NVARCHAR(100)  NULL,
        ExceptionApproved   BIT            NULL,
        ExceptionApprover   NVARCHAR(256)  NULL,
        ExceptionReason     NVARCHAR(1000) NULL,
        ExceptionExpires    DATE           NULL,
        ItemCreatedUtc      DATETIME2(0)   NULL,
        ItemModifiedUtc     DATETIME2(0)   NULL,
        InventoryAgentId    NVARCHAR(100)  NULL,   -- dash.AgentInventory's: the copy that counts, where the load matched the row to an agent
        MatchKind           VARCHAR(12)    NOT NULL CONSTRAINT DF_DashAgentTracker_Match DEFAULT ('None')
                                           CONSTRAINT CK_DashAgentTracker_Match CHECK (MatchKind IN ('Id', 'NameOwner', 'Name', 'Ambiguous', 'None')),
        INDEX IX_DashAgentTracker_Inventory (InventoryAgentId)
    );

/* Every copy of a row's agent the load found: by an ID the list gives (Id), else by the agent's name (NameOwner where
   the owner is the row's too, else Name). A name several agents share in one environment links none (Ambiguous). */
IF OBJECT_ID(N'dash.AgentTrackerAgent', N'U') IS NULL
    CREATE TABLE dash.AgentTrackerAgent
    (
        ItemId            INT            NOT NULL,
        InventoryAgentId  NVARCHAR(100)  NOT NULL,
        Environment       NVARCHAR(400)  NULL,
        IsProduction      BIT            NOT NULL CONSTRAINT DF_DashAgentTrackerAgent_Prod DEFAULT (0),   -- in a production environment
        MatchKind         VARCHAR(12)    NOT NULL CONSTRAINT CK_DashAgentTrackerAgent_Match CHECK (MatchKind IN ('Id', 'NameOwner', 'Name')),
        CONSTRAINT PK_DashAgentTrackerAgent PRIMARY KEY (ItemId, InventoryAgentId),
        INDEX IX_DashAgentTrackerAgent_Agent (InventoryAgentId)
    );

/* The list's review columns (dash.AgentTrackerControlColumn names them): each row's answer to each, as text. */
IF OBJECT_ID(N'dash.AgentTrackerControl', N'U') IS NULL
    CREATE TABLE dash.AgentTrackerControl
    (
        ItemId       INT            NOT NULL,
        ControlName  NVARCHAR(200)  NOT NULL,   -- the column's display name
        Value        NVARCHAR(200)  NULL,       -- Yes, No, or the choice picked
        CONSTRAINT PK_DashAgentTrackerControl PRIMARY KEY (ItemId, ControlName)
    );

/* The catalog of assets approved for reuse, where the settings name its list (on the tracker's site). */
IF OBJECT_ID(N'dash.AgentReuseAsset', N'U') IS NULL
    CREATE TABLE dash.AgentReuseAsset
    (
        ItemId    INT            NOT NULL CONSTRAINT PK_DashAgentReuseAsset PRIMARY KEY,   -- the list item's ID
        Name      NVARCHAR(400)  NULL,
        Category  NVARCHAR(200)  NULL,
        Status    NVARCHAR(100)  NULL
    );

IF OBJECT_ID(N'dash.AgentTrackerLoad', N'U') IS NULL
    CREATE TABLE dash.AgentTrackerLoad
    (
        LoadId       INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashAgentTrackerLoad PRIMARY KEY,
        LoadedUtc    DATETIME2(0)   NOT NULL CONSTRAINT DF_DashAgentTrackerLoad_Loaded DEFAULT (SYSUTCDATETIME()),
        Source       NVARCHAR(20)   NOT NULL,   -- SharePoint (the nightly read) or File (the list's CSV export)
        LoadedBy     NVARCHAR(256)  NULL,
        FileName     NVARCHAR(260)  NULL,
        RowsRead     INT            NOT NULL,
        RowsSkipped  INT            NOT NULL,
        MatchedById  INT            NOT NULL,   -- rows with an agent ID that is in the inventory
        MatchedByName INT           NOT NULL,   -- rows matched on the name, or the name and the owner
        Ambiguous    INT            NOT NULL,   -- rows whose name several agents share
        Unmatched    INT            NOT NULL,
        Copies       INT            NOT NULL CONSTRAINT DF_DashAgentTrackerLoad_Copies DEFAULT (0),   -- the agents linked, every copy counted
        Assets       INT            NULL,       -- the reuse catalog's rows, where it was read
        ColumnsMissing NVARCHAR(2000) NULL      -- the mapped columns the list does not have, separated by semicolons
    );

/* Which list column each field is read from, by the column's display name (Admin > Agent tracker). A field with no
   column name is not read. The fields are the columns of dash.AgentTracker, AgentId being its TrackerAgentId. */
IF OBJECT_ID(N'dash.AgentTrackerColumn', N'U') IS NULL
    CREATE TABLE dash.AgentTrackerColumn
    (
        Field       VARCHAR(40)    NOT NULL CONSTRAINT PK_DashAgentTrackerColumn PRIMARY KEY,
        SortOrder   INT            NOT NULL,
        ColumnName  NVARCHAR(200)  NULL,
        UpdatedBy   NVARCHAR(256)  NULL,
        UpdatedUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_DashAgentTrackerColumn_Updated DEFAULT (SYSUTCDATETIME())
    );
INSERT INTO dash.AgentTrackerColumn (Field, SortOrder, ColumnName, UpdatedBy)
SELECT v.Field, v.SortOrder, v.ColumnName, N'install'
FROM (VALUES
           (1, 'AgentName', N'Title'),
           (2, 'AgentId', N'AgentId'),
           (3, 'Environment', N'Environment'),
           (4, 'TechnicalOwner', N'Technical Owner'),
           (5, 'BusinessOwner', N'Business Owner'),
           (6, 'BusinessArea', N'Business Area'),
           (7, 'UseCase', N'Use Case'),
           (8, 'Category', N'Category'),
           (9, 'LifecycleStage', N'Lifecycle Stage'),
           (10, 'Wave', N'Onboarding Wave'),
           (11, 'AssignedTo', N'Assigned to'),
           (12, 'SharedUsers', N'Number of Users Shared'),
           (13, 'QualifiedIntakeDate', N'Qualified Intake Date'),
           (14, 'ProductionDate', N'Production Date'),
           (15, 'ExpectedHours', N'Expected Value'),
           (16, 'ValueMeasure', N'Measurement Approach'),
           (17, 'ValidatedHours', N'Validated Value'),
           (18, 'ValidatedAmount', N'Validated Financial Value'),
           (19, 'BenefitType', N'Benefit Type'),
           (20, 'ValidatedBy', N'Validated By'),
           (21, 'ValidatedDate', N'Validated Date'),
           (22, 'ReusedAsset', N'Reused Asset'),
           (23, 'EstimatedBuildHours', N'Estimated Build Hours'),
           (24, 'ActualBuildHours', N'Actual Build Hours'),
           (25, 'LastReviewDate', N'Last Review Date'),
           (26, 'NextReviewDate', N'Next Review Date'),
           (27, 'NextAction', N'Next Action'),
           (28, 'ActionOwner', N'Action Owner'),
           (29, 'DueDate', N'Due Date'),
           (30, 'GovernanceStatus', N'Governance Status'),
           (31, 'ExceptionApproved', N'Exception Approved'),
           (32, 'ExceptionApprover', N'Exception Approver'),
           (33, 'ExceptionReason', N'Exception Reason'),
           (34, 'ExceptionExpires', N'Exception Expires')
     ) AS v (SortOrder, Field, ColumnName)
WHERE NOT EXISTS (SELECT 1 FROM dash.AgentTrackerColumn AS c WHERE c.Field = v.Field);

/* The list's review columns, by display name (Admin > Agent tracker): each is a control, and the required ones are
   what an agent in production must meet to count as compliant. None at install: the list's own are added on the page. */
IF OBJECT_ID(N'dash.AgentTrackerControlColumn', N'U') IS NULL
    CREATE TABLE dash.AgentTrackerControlColumn
    (
        ColumnName  NVARCHAR(200)  NOT NULL CONSTRAINT PK_DashAgentTrackerControlColumn PRIMARY KEY,
        Required    BIT            NOT NULL CONSTRAINT DF_DashAgentTrackerControlColumn_Required DEFAULT (1),
        UpdatedBy   NVARCHAR(256)  NULL,
        UpdatedUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_DashAgentTrackerControlColumn_Updated DEFAULT (SYSUTCDATETIME())
    );

IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerPassValues')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerPassValues', N'Yes;Approved;Complete;Completed;Not required', N'The answers that count a control as met, separated by semicolons.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerQualifiedControl')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerQualifiedControl', N'', N'A row is a qualified request when it has a qualified intake date. Name a control here to count a row as qualified when that control is met too, for a list with no intake date yet.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerProductionStages')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerProductionStages', N'Production', N'The lifecycle stages that mean an agent is in production, separated by semicolons.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerProductionEnvironments')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerProductionEnvironments', N'', N'The environments an onboarded agent ends in, by name, separated by semicolons: the copy there is the one that counts. Empty: the agents the workbook lists as in production.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerClosedStages')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerClosedStages', N'Retired;Cancelled;Rejected', N'The lifecycle stages that take an agent out of the measures, separated by semicolons.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerExemptCategories')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerExemptCategories', N'', N'The categories the value and reuse measures do not apply to, separated by semicolons. Empty: they apply to every category.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentTrackerReviewMonths')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentTrackerReviewMonths', N'12', N'Months between lifecycle reviews (1 to 60): where the list gives no next review date, it is this long after the last review, or after the production date.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentReuseApprovedStatuses')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentReuseApprovedStatuses', N'Approved', N'The statuses that count a reuse catalog asset as approved, separated by semicolons. Empty: every asset on the list.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'AgentReuseAssetColumns')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'AgentReuseAssetColumns', N'Name=Title;Category=Category;Status=Status', N'The reuse catalog''s columns, as Field=Column name, separated by semicolons.', N'install');

/*
    Who answers for each entry of the Reporting Directory (the glossary's terms, metrics and data sources): a team or
    a role, set by a Glossary manager on the Glossary page's Owners tab. Owners are kept here, in the organization's
    own database, never in the product's files. An entry's own owner comes first, then its section's (terms and
    metrics), then the whole directory's.
      Scope    Directory (KeyName '*'), Section (a section's key) or Entry (the entry's number: T-012, M-210, D-03)
      Owner    the team or role
      Contact  where to reach it: a shared mailbox or a channel (optional)
    Setting an owner changes no definition: the definitions stay the product's.
*/
IF OBJECT_ID(N'dash.DirectoryOwner', N'U') IS NULL
    CREATE TABLE dash.DirectoryOwner
    (
        Scope       VARCHAR(10)    NOT NULL CONSTRAINT CK_DashDirectoryOwner_Scope CHECK (Scope IN ('Directory', 'Section', 'Entry')),
        KeyName     NVARCHAR(80)   NOT NULL,
        Owner       NVARCHAR(200)  NOT NULL,
        Contact     NVARCHAR(256)  NULL,
        UpdatedBy   NVARCHAR(256)  NULL,
        UpdatedUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_DashDirectoryOwner_Updated DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_DashDirectoryOwner PRIMARY KEY (Scope, KeyName)
    );

/*
    Business wins: the list the business keeps of what Copilot changed for a team (a SharePoint list, a win per row),
    each claimed by the team and validated by the center of excellence. Read each night by tools\Import-BusinessWins.ps1
    where the settings name the list (on the agent onboarding tracker's site unless they name another), or loaded from
    the list's CSV export. Each load replaces the list whole; dash.BusinessWinLoad keeps every load. The list's columns
    are found by the display names dash.BusinessWinColumn maps each field to (Admin > Business wins list).
    Wins are the business's own account of value: no usage, adoption or license figure reads them.
      Status       the list's status read by the words Admin > Business wins list sets: Validated, UnderReview, Rejected or
                   Claimed (any other word). A win the list calls validated with no validation date is Claimed.
      Unit         HoursYear (hours a year), HoursOnce (hours once), Count or Percent: the unit the list gives, where it
                   is one of these; Amount is kept only then. No money amount is read.
      InventoryAgentId  dash.AgentInventory's agent, where the list's agent ID is one the inventory has
*/
IF OBJECT_ID(N'dash.BusinessWin', N'U') IS NULL
    CREATE TABLE dash.BusinessWin
    (
        ItemId            INT            NOT NULL CONSTRAINT PK_DashBusinessWin PRIMARY KEY,   -- the list item's ID
        Title             NVARCHAR(400)  NOT NULL,
        UseCase           NVARCHAR(400)  NULL,
        Team              NVARCHAR(200)  NULL,
        AgentIdText       NVARCHAR(400)  NULL,   -- the agent IDs as the list gives them
        CopilotApp        NVARCHAR(200)  NULL,
        Outcome           NVARCHAR(4000) NULL,
        ValueType         NVARCHAR(100)  NULL,   -- Time, Quality, Risk, Revenue, Cost: a kind of value, never an amount of money
        Amount            DECIMAL(19, 2) NULL,
        UnitText          NVARCHAR(100)  NULL,   -- the unit as the list gives it
        Unit              VARCHAR(10)    NULL CONSTRAINT CK_DashBusinessWin_Unit CHECK (Unit IN ('HoursYear', 'HoursOnce', 'Count', 'Percent')),
        AchievedDate      DATE           NULL,
        ListStatus        NVARCHAR(100)  NULL,   -- the status as the list gives it
        Status            VARCHAR(12)    NOT NULL CONSTRAINT CK_DashBusinessWin_Status CHECK (Status IN ('Claimed', 'UnderReview', 'Validated', 'Rejected')),
        ValidatedBy       NVARCHAR(256)  NULL,
        ValidatedDate     DATE           NULL,
        Evidence          NVARCHAR(2000) NULL,
        MetricRefs        NVARCHAR(400)  NULL,   -- the metrics it bears on, as the metric directory writes them (M-210; M-001)
        SubmittedBy       NVARCHAR(256)  NULL,
        ItemCreatedUtc    DATETIME2(0)   NULL,
        ItemModifiedUtc   DATETIME2(0)   NULL,
        InventoryAgentId  NVARCHAR(100)  NULL,
        INDEX IX_DashBusinessWin_Status (Status) INCLUDE (Team, Unit, Amount),
        INDEX IX_DashBusinessWin_Agent (InventoryAgentId)
    );

IF OBJECT_ID(N'dash.BusinessWinLoad', N'U') IS NULL
    CREATE TABLE dash.BusinessWinLoad
    (
        LoadId          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_DashBusinessWinLoad PRIMARY KEY,
        LoadedUtc       DATETIME2(0)   NOT NULL CONSTRAINT DF_DashBusinessWinLoad_Loaded DEFAULT (SYSUTCDATETIME()),
        Source          NVARCHAR(20)   NOT NULL,   -- SharePoint (the nightly read) or File (the list's CSV export)
        LoadedBy        NVARCHAR(256)  NULL,
        FileName        NVARCHAR(260)  NULL,
        RowsRead        INT            NOT NULL,
        RowsSkipped     INT            NOT NULL,   -- no item ID, or no title
        Validated       INT            NOT NULL,
        Claimed         INT            NOT NULL,   -- claimed or under review
        Rejected        INT            NOT NULL,
        ValidatedNoDate INT            NOT NULL,   -- called validated on the list, with no validation date: counted as claimed
        AgentsMatched   INT            NOT NULL,   -- wins whose agent ID the inventory has
        AgentsUnmatched INT            NOT NULL,   -- wins with an agent ID the inventory does not have
        UnitsNotRead    INT            NOT NULL,   -- wins with an amount not read: a unit that is not hours, a count or a percent (money included), no unit, or not a number
        UnknownMetrics  NVARCHAR(2000) NULL,       -- metric numbers the metric directory does not have, separated by semicolons
        ColumnsMissing  NVARCHAR(2000) NULL        -- the mapped columns the list does not have, separated by semicolons
    );

/* Which list column each field is read from, by the column's display name (Admin > Business wins list). A field with no
   column name is not read. The fields are the columns of dash.BusinessWin; AgentId is its AgentIdText, Unit its UnitText
   and Status its ListStatus. */
IF OBJECT_ID(N'dash.BusinessWinColumn', N'U') IS NULL
    CREATE TABLE dash.BusinessWinColumn
    (
        Field       VARCHAR(40)    NOT NULL CONSTRAINT PK_DashBusinessWinColumn PRIMARY KEY,
        SortOrder   INT            NOT NULL,
        ColumnName  NVARCHAR(200)  NULL,
        UpdatedBy   NVARCHAR(256)  NULL,
        UpdatedUtc  DATETIME2(0)   NOT NULL CONSTRAINT DF_DashBusinessWinColumn_Updated DEFAULT (SYSUTCDATETIME())
    );
INSERT INTO dash.BusinessWinColumn (Field, SortOrder, ColumnName, UpdatedBy)
SELECT v.Field, v.SortOrder, v.ColumnName, N'install'
FROM (VALUES
           (1, 'Title', N'Title'),
           (2, 'UseCase', N'Use Case'),
           (3, 'Team', N'Team'),
           (4, 'AgentId', N'Agent ID'),
           (5, 'CopilotApp', N'Copilot App'),
           (6, 'Outcome', N'Outcome'),
           (7, 'ValueType', N'Value Type'),
           (8, 'Amount', N'Amount'),
           (9, 'Unit', N'Unit'),
           (10, 'AchievedDate', N'Achieved'),
           (11, 'Status', N'Status'),
           (12, 'ValidatedBy', N'Validated By'),
           (13, 'ValidatedDate', N'Validated On'),
           (14, 'Evidence', N'Evidence'),
           (15, 'MetricRefs', N'Metrics'),
           (16, 'SubmittedBy', N'Created By')
     ) AS v (SortOrder, Field, ColumnName)
WHERE NOT EXISTS (SELECT 1 FROM dash.BusinessWinColumn AS c WHERE c.Field = v.Field);

IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'BusinessWinValidatedWords')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'BusinessWinValidatedWords', N'Validated;Approved;Confirmed', N'The list statuses that mean the center of excellence validated a business win, separated by semicolons. A win also needs a validation date to count as validated.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'BusinessWinReviewWords')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'BusinessWinReviewWords', N'Under review;In review;Reviewing', N'The list statuses that mean a business win is being reviewed, separated by semicolons.', N'install');
IF NOT EXISTS (SELECT 1 FROM dash.Setting WHERE Name = N'BusinessWinRejectedWords')
    INSERT INTO dash.Setting (Name, Value, Description, UpdatedBy)
    VALUES (N'BusinessWinRejectedWords', N'Rejected;Declined;Withdrawn', N'The list statuses that mean a business win was not accepted, separated by semicolons. Any other status counts as claimed.', N'install');
