-- =====================================================================================
-- NS Shemroon — کاربران اولیه‌ی شعب + دسترسی ادمین کل به ماژول شعبه
-- ساخته‌شده: 2026-10-22
-- idempotent: اجرای دوباره ضرری ندارد؛ کاربری که از قبل وجود دارد دست نمی‌خورد (رمزش عوض نمی‌شود).
-- اجرا بعد از schema.sql:  sqlcmd -S <server> -d <db> -I -f 65001 -i seed-branch-users.sql
-- رمزها فقط به‌صورت هش (PBKDF2-SHA256، ۱۰۰٬۰۰۰ تکرار، همان PasswordHasher اپ) در این فایل‌اند.
-- رمزهای اولیه در فایل جداگانه‌ی branch-users-initial-passwords.local.txt (نزد صاحب پروژه) است.
-- رمز ERP کاربران شعبه خالی است؛ هر کاربر بعداً از /users.html رمز ERP شخصی خودش را می‌گیرد.
-- =====================================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRAN;

-- ۱) ادمین کل: هر کاربر فعال با PricingRole = Admin که پروفایل شعبه ندارد → «ادمین کل» شعبه با دسترسی همه‌ی شعب
INSERT INTO [branch].[BranchProfiles]
  ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
SELECT u.[Id], N'SuperAdmin', 0, N'ادمین کل', N'', N'', 1, 1, SYSUTCDATETIME()
FROM [dbo].[AppUsers] u
WHERE u.[PricingRole] = N'Admin' AND u.[IsActive] = 1
  AND NOT EXISTS (SELECT 1 FROM [branch].[BranchProfiles] p WHERE p.[AppUserId] = u.[Id]);

-- ۲) یک کاربر برای هر شعبه (فقط ماژول شعبه؛ PricingRole = NULL)
DECLARE @id int;
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'Tajrish-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'Tajrish-Branch', N'شعبه تجریش', N'YaWAbikBCTnQwOaE4iEACzzTfnaLG2O9ImB0oOiiHP4kQRlFv4ZT8+YKLeUurVwN', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 11, N'انبار شعبه تجریش', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'BaghFerdows-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'BaghFerdows-Branch', N'شعبه باغ فردوس', N'7AcDzPHsP0h4emhHxVvcuV1HaWKAoJ2rY7NutGvIq0DzLIV+4H3/ITF6neFLbHkd', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 1047, N'انبار شعبه باغ فردوس', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'Jordan-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'Jordan-Branch', N'شعبه جردن', N'Fuuia6KeFp7e3ZrnZCtm4nfWJ8+9c/8GUnEckuuCdv5k2W/Ck7SeN8HFcZmx2Wk3', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 37, N'انبار شعبه جردن', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'JamCenter-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'JamCenter-Branch', N'شعبه جم سنتر', N'goHiQxC0imV6DJl3vxUGsG3PA5XqjsxXnMuJ9SFcLmPaDz7u6Yvht0NhQGIXEb2F', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 40, N'انبار شعبه جمسنتر', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'Sazmani-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'Sazmani-Branch', N'شعبه سازمانی', N'GhtiOIZRlmVB2U6/nLq/4aP7j8/bksm0LzYWhoPYesKyP5pxm7yJGRN0vP8TOp9N', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 41, N'انبار شعبه سازمانی', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'SaadatAbad-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'SaadatAbad-Branch', N'شعبه سعادت آباد', N'MjGyO8eIbVXcBinwGB11cdxWQQh78b43v5CjSSYBpNdksZpuXslfO1/rdMOtXPLM', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 1046, N'انبار شعبه سعادت آباد', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'ShemroonBorani-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'ShemroonBorani-Branch', N'شعبه شمرون بورانی', N'6MNgXh0LFWhVRcY6K9u8WfXTqQ73q6efENmV3uy4Nu0tn2+yDKVS/vKvpixUaEGT', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 42, N'انبار شعبه شمرون بورانی', N'', N'', 0, 1, SYSUTCDATETIME());
END
IF NOT EXISTS (SELECT 1 FROM [dbo].[AppUsers] WHERE [Username] = N'Niavaran-Branch')
BEGIN
  INSERT INTO [dbo].[AppUsers] ([Username], [DisplayName], [PasswordHash], [PricingRole], [IsActive], [CreatedAt], [FailedLoginCount])
  VALUES (N'Niavaran-Branch', N'شعبه نیاوران', N'oSQcutC1jzs1PHyNKbunsW8VtPARBM6jvxKcXC9mCk+rH6s55FOTHjz26IsH+Smw', NULL, 1, SYSUTCDATETIME(), 0);
  SET @id = SCOPE_IDENTITY();
  INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
  VALUES (@id, N'Branch', 44, N'انبار شعبه نیاوران', N'', N'', 0, 1, SYSUTCDATETIME());
END
COMMIT;
SELECT u.[Username], p.[BranchRole], p.[FacilityId], p.[FacilityName] FROM [dbo].[AppUsers] u JOIN [branch].[BranchProfiles] p ON p.[AppUserId] = u.[Id] ORDER BY p.[FacilityId];
