# How to use HisabERP

A step-by-step guide to the current HisabERP desktop application.

**Start with Steps 1–6 when setting up a business.** After that, use the sections you need for daily work. Steps marked optional are needed only when that situation applies. Button and field names appear in **bold** so you can find them in the app.

## Find the section you need

| What you want to do | Start here |
|---|---|
| Activate the app and sign in | [Step 1](#step-1-open-and-activate-hisaberp) |
| Set up business details and backups | [Step 5](#step-5-save-your-business-details) |
| Add or manage suppliers | [Step 7](#step-7-add-a-supplier) |
| Create products and manage stock | [Step 9](#step-9-create-a-product-and-enter-opening-stock) |
| Show products to a customer | [Product gallery](#show-products-to-a-customer) |
| Record a purchase, including a new item | [Step 15](#step-15-start-a-purchase-with-existing-items) |
| View a purchase and compare supplier rates | [Step 18](#step-18-open-a-saved-purchase) |
| Return stock or record supplier credit/debit notes | [Step 20](#step-20-return-stock-to-a-supplier) |
| Create a sale and manage customer balances | [Step 22](#step-22-find-or-add-a-customer-while-billing) |
| Set up WhatsApp and send payment reminders | [Step 28](#step-28-configure-whatsapp-settings-optional) |
| Record freight, salaries, gifts, and other expenses | [Step 30](#step-30-record-a-business-expense) |
| Use Overview and Accounts & reports | [Step 32](#step-32-use-overview-and-select-a-date-range) |
| Back up, restore, or import data | [Step 34](#step-34-create-a-manual-backup) |
| Renew a license or recover owner sign-in | [Step 37](#step-37-check-or-renew-your-license) |
| Move to another computer | [Step 39](#step-39-move-hisaberp-to-another-computer) |
| Log out and finish the day | [Step 40](#step-40-finish-the-day-and-log-out) |

## Step 1: Open and activate HisabERP

1. Open the HisabERP application supplied for your computer. On macOS, open **HisabPro.app**.
2. For a new independent business, expand **Activate a separate business instead** and find the **installation ID**.
3. Share that ID with HisabERP support and request a signed license file.
4. Click **Choose signed license file** and select the file supplied by support.
5. Check the license message. Continue when the license is accepted.

The license belongs to that installation. Keep your installation ID and license file for future support or renewal. You do not need to generate a license yourself.

**Already using HisabERP on a licensed desktop?** On the updated phone app, choose **Scan desktop QR** or paste its pairing key, then **Connect to my desktop**. The phone uses the desktop license for the shared business; do not look for or import the desktop license file on your phone. On the updated desktop, open **System settings → Sync devices → Start Local Wi-Fi pairing → Show pairing QR and key**. Keep both devices on the same Wi-Fi and the desktop signed in and open. This local mode needs no hosting, domain or internet. See [device pairing instructions](docs/mobile-sync.md#step-3-pair-another-device).

## Step 2: Set the owner sign-in

1. After activation, ask HisabERP support for a signed owner recovery file for this installation.
2. On the login screen, expand **Reset password (old password not required)** and click **Select recovery file**.
3. Enter the owner's 10-digit mobile number without a country code.
4. Enter a password with at least eight characters, then confirm it.
5. Click **Reset owner sign-in**, then sign in with the mobile number and password.

The signed recovery file is single-use and replaces account creation. HisabERP has no shared default username and password.

## Step 3: Sign in on later visits

1. Open HisabERP.
2. Enter the saved **Mobile number** and **Password**. Older installations may still use their existing username until credentials are reset.
3. Click **Sign in**, or press **Enter** while in either field.
4. If an error appears, correct the username/password and try again. Use [Step 38](#step-38-recover-a-forgotten-owner-username-or-password) if you cannot remember them.

## Step 4: Learn the tabs and balance labels

Use the left sidebar to move between these pages:

| Tab or option | What it is for |
|---|---|
| **Overview** | Date-based business totals, quick actions, stock alerts, and recent activity. |
| **Products & stock** | Product details, prices, opening stock, stock adjustments, categories, and supplier purchase rates. |
| **Gallery** | A visual product collection with photos, selling prices, availability, and a customer showcase mode. |
| **Sales & billing** | Customers, new bills, money received, old balances, customer credit, and sales history. |
| **Purchases** | Supplier bills, received stock, new items, purchase history, stock returns, and supplier notes. |
| **Expenses** | Money already paid for freight, salaries, gifts, rent, and other business costs. |
| **Suppliers** | Supplier names, contacts, tax details, and addresses. |
| **Accounts & reports** | Sales/purchase summaries, collections, outstanding balances, GST summary, expenses, and stock estimates. |
| **Business settings** | Your business identity, address, state code, financial year, and document prefixes. |
| **System settings → Backup settings** | Backup folder, automatic backup plan, and **Back up now**. |
| **System settings → Restore & import** | Restore an existing HisabERP backup or import supported CSV modules. |
| **System settings → License & recovery** | Installation ID, license renewal, and owner account recovery. |
| **System settings → WhatsApp settings** | Payment reminder integration settings. |
| **Log out** | Return to sign-in; located below your account name at the bottom of the sidebar. |

Click **System settings** to expand or collapse its options.

Understand these labels before entering payments:

| Label | Meaning |
|---|---|
| **Supplier ko dena hai** | Money your business still owes suppliers. |
| **Customer se lena hai** | Money customers still owe your business. |
| **Customer credit** or advance | Money a customer has already paid that remains available for a future purchase. It appears with a minus sign, such as **-₹100.00**. |
| **Supplier credit available** | A credit balance with a supplier after recorded purchases, payments, returns, and notes. |
| **Collect today** | The new bill plus any selected old balance, minus customer credit being used. |
| **Received today** | New money actually received now; do not enter an old advance again here. |
| **Change to give back** | Excess cash to return to the customer. |

Calendar icons open date selection. On pages with separate forms and lists, each area may scroll independently. Expand optional sections to see additional fields.

## Show products to a customer

1. Save product details and optional photos in **Products & stock**, then open **Gallery** in the sidebar.
2. Search by product name, code, category, description, or category details. Use the category and sort menus, **In stock only**, or **With photos** to narrow the collection.
3. Turn off **Show prices** if you want to present photos and details without prices.
4. Click **Show to customer** to hide the sidebar, business header, and low-stock ticker. Your trade name (or business name) heads the collection.
5. Select a product to open its larger photo, description, category details, selling price, and availability. Use **Previous**, **Next**, or the left/right arrow keys to browse.
6. Press **Escape** or **Back to collection** to close the product. Use **Exit showcase** or press **Escape** again to return to the workspace.
7. Click **Refresh** after changing products or stock. Archived products do not appear. Products without a photo display an initial; zero-price products show **Ask for price**.

Gallery does not change stock or create a bill. Prices are per unit; confirm final taxes and totals in **Sales & billing**. Showcase presents the catalog on this device; it does not create a public link or restrict access with a separate customer account.

On Windows and macOS, open a product and select **Try in customer's room** to import a room photo, detect a floor or wall with free on-device AI, and preview tiles, flooring or paint. You can switch products, correct edges, protect furniture, compare the original, and export a PNG. The first use downloads a 238 MB model; later detections work offline. No API account, card or paid AI service is required. Follow the [room visualizer setup and showroom guide](docs/ROOM_VISUALIZER.md); confirm colours and dimensions with physical samples before purchase.

## Step 5: Save your business details

1. Open **Business settings**.
2. Enter the **Registered business name**.
3. Add your trade/display name, owner/contact name, business phone numbers, and email as needed.
4. Add your GSTIN if applicable, business address, city, state, **State code**, and PIN code.
5. Select **Financial year starts in**.
6. Set the **Sales invoice prefix** and **Purchase number prefix** if you want different prefixes.
7. Review the profile preview and click **Save business settings**.

These settings supply defaults for new documents and reports. Changing them does not rewrite saved bills. A document prefix changes future numbers; it does not restart numbering each financial year.

## Step 6: Set up your backup plan

1. Open **System settings → Backup settings**.
2. Click **Choose folder** and select an existing backup folder separate from the working business-data folder.
3. Enter **Back up every (days)**, for example `1` for daily backups.
4. Enter **Keep this many backups**, for example `30`.
5. Click **Save backup plan**.
6. Click **Back up now** to create and check your first copy.
7. Check the success message and backup location.

Frequency and retention accept values from 1 to 365. Automatic backups are checked while the app is running, including after sign-in; the app cannot make scheduled backups while closed. Keep the chosen drive/folder available. Backups contain business data, so protect access to the backup folder.

## Step 7: Add a supplier

1. Open **Suppliers**.
2. Click **+ New** or **Clear form** to start a new supplier.
3. Enter **Firm / business name**. This is the required name.
4. Optionally enter the owner/contact person, GSTIN, primary/alternate phone, and email.
5. Add address, city, state, state code, PIN code, and notes as needed.
6. Click **Add supplier**.

Saved active suppliers can be selected in Purchases to fill their saved name and tax/state details.

## Step 8: Find, edit, archive, or reactivate a supplier

1. In **Suppliers**, use **Search suppliers...** to find the supplier.
2. Select the supplier in the list.
3. Click **Edit selected**, make changes, and click **Save changes**.
4. To stop using the supplier for new purchases, select it and click **Archive supplier**.
5. To use an archived supplier again, find and select it, then click **Reactivate supplier**.

Archiving keeps previous purchase records. Supplier history on saved purchases continues to show the details recorded on those purchases.

## Step 9: Create a product and enter opening stock

Use this method for items you already own when starting the app. If you are receiving new goods on a purchase bill, you can create the item during that purchase instead; see [Step 16](#step-16-add-a-new-item-directly-during-a-purchase).

1. Open **Products & stock** and click **+ New item**.
2. Enter the **Item name** and **Unit**, such as `each`, `kg`, `box`, or `meter`.
3. Enter an item code/SKU, or leave it blank for an automatic code.
4. Select a category if needed; otherwise, the item uses **General**.
5. Enter the purchase price and selling price when available.
6. For existing physical stock that has not already been recorded through a purchase/import, enter **Opening stock**.
7. Set **Low-stock alert at** if you want a reorder alert. `0` turns that alert off.
8. Expand **Tax & additional details** for GST rate, HSN/SAC, barcode, and description.
9. Click **Create product**.

**Enter stock once.** Do not add the same quantity as opening stock and again through Purchases. SKU and barcode values must be unique, ignoring letter case. The unit becomes fixed after stock transactions exist.

## Step 10: Create categories and custom item fields

1. In the product form, click **Categories**.
2. Click **+ New** to create a category, or select an existing category to edit it.
3. Enter the category name and optional description.
4. Expand **Custom fields (optional)** if the category needs additional information.
5. Enter field definitions using the examples below, following the field's on-screen instructions.
6. Click **Create category** or **Save category changes**.
7. Select that category on a product and fill its category fields.
8. Save the product separately to save the product's field values.

| Example definition | What it adds |
|---|---|
| `Brand` | A text field. |
| `Size=S|M|L|XL` | A choice from a dropdown. |
| `Size!=S|M|L|XL` | A required choice. |
| `Weight:number` | A numeric field. |
| `Date:date` | A date value. |
| `Available:yes/no` | A yes/no value. |

## Step 11: Search, filter, and edit stock items

1. Open **Products & stock**. The stock list is on the left and the product form is on the right.
2. Search by name, code, barcode, category, or custom details.
3. Choose a filter: **Active items**, **All items**, **Low stock**, **Out of stock**, or **Archived**.
4. Select an item to see its on-hand quantity, stock status, and details.
5. Change editable fields and click **Save changes**.
6. Use **Refresh** to reload saved information.

Searching or refreshing preserves unfinished product edits. Before switching to another item or starting a new one, save the changes or use the discard options. **Keep editing** returns to the current draft; **Discard & continue** abandons it and continues the requested navigation. **Discard changes** reloads the saved product values.

## Step 12: Adjust stock and check stock movements

1. Select a saved active item in **Products & stock**.
2. Expand **Adjust stock**.
3. Enter the **Quantity change**: positive to add, negative to remove.
4. Enter the reason/reference, such as a physical stock-count correction.
5. Click **Record adjustment**.
6. Expand **Recent stock movements** to see the latest 20 recorded transactions for the item.

Example: the app shows 10 units, but your physical count is 8. Enter **-2**, not 8. Use Purchases for newly purchased stock and supplier returns for goods going back to a supplier, so their related documents are recorded too.

## Step 13: Archive or restore a product

1. Select the item in **Products & stock**.
2. Save or discard unfinished edits first.
3. Click **Archive product** to remove it from active item choices.
4. To bring it back, choose the **Archived** filter, select it, and click **Restore product**.

Archiving does not erase purchase or stock history. You can still view an archived item's recorded supplier purchase rates.

## Step 14: Use low-stock alerts and the red footer ticker

1. Set an item's **Low-stock alert at** value to a number greater than zero and save it.
2. When the active item's stock reaches or falls below that level, it appears as low stock.
3. Use the **Low stock** filter or **Overview → Stock to watch** to review alerts.
4. Watch the red footer ticker for item names, codes, quantities left, and reorder levels while working in the app.
5. Record new purchases when stock arrives. The alert clears when the item's quantity rises above its reorder level.

The ticker includes all qualifying items, refreshes after stock operations and every 30 seconds, and hides when there are no alerts. It scrolls continuously with no pause button or hover pause. Items without a configured reorder level do not enter the ticker simply because their quantity is zero.

## Step 15: Start a purchase with existing items

1. Open **Purchases → New purchase**.
2. Choose a **Saved supplier**, or enter **Supplier name** directly for this bill.
3. Enter the supplier invoice number and purchase date.
4. Check supplier GSTIN, your state code, and supplier state code.
5. Under **Items received**, choose an existing item and click **+ Add**.
6. Enter the received **Quantity**, **Rate**, **GST %**, and **Disc. %**.
7. Add the remaining items. Use **×** to remove an unwanted draft line.
8. Complete charges, GST basis, and payment using [Step 17](#step-17-complete-purchase-gst-charges-and-payment).

Both two-digit state codes are required by the current purchase form, including when the purchase's GST amount is zero. A supplier name typed directly on a purchase is recorded on that bill; use the **Suppliers** tab to create a reusable directory entry.

## Step 16: Add a new item directly during a purchase

1. In **Purchases → New purchase → Items received**, click **+ New item**.
2. Enter the item name, unit, received quantity, and purchase rate directly on the new line.
3. Enter GST and discount percentages if needed.
4. Expand **Item details (optional)** to set the selling price, item code, or HSN/SAC. Leave the item code blank for automatic generation.
5. If the app finds a matching saved item, check the suggestion and choose **Use this existing item** to avoid a duplicate. The purchase quantity, rate, discount, and GST you entered are retained.
6. Finish the bill and click **Save purchase**.
7. Check the success message. The new item now appears in **Products & stock**, and the received quantity has been added to stock.

There is no second product-entry or opening-stock step. New items are created in **General**; change their category later if needed. A draft or removed line creates no saved product. A failed purchase does not leave a partly created product or stock receipt behind.

If a code is already used by an archived item, restore and use that item, or use a genuinely different code for a different item. For distinct variants sharing a name, give them separate item codes.

## Step 17: Complete purchase GST, charges, and payment

1. Check **Item prices include GST** against the supplier bill.
2. Use each item's GST percentage as recorded on the bill. The state codes determine the CGST/SGST or IGST split.
3. Click **+ Freight or service** for freight, handling, or service lines. Enter the description, unit, quantity, rate, GST, and discount as needed. These lines do not create products or change stock.
4. Use **Other charges · no GST** only for additional non-GST charges.
5. Enter **Amount paid** and select the payment method. **Credit** can be used for an unpaid purchase.
6. Check the subtotal, discount, GST/tax breakdown, total, and **Supplier ko dena hai**.
7. Click **Save purchase** and wait for the success message.

Saving receives stock for product lines and updates their latest purchase prices. The amount paid cannot exceed the purchase total. Recording a payment method records what happened; it does not send money to the supplier.

## Step 18: Open a saved purchase

1. Open **Purchases → History**.
2. Search by supplier, purchase number, or supplier bill number if needed.
3. Click a purchase row or its **Open purchase** link.
4. Review the supplier, supplier bill number, date, and whether rates include GST.
5. Under **What you purchased**, review item names, quantities, rates, discounts, GST, and line totals.
6. Expand **Supplier GST & state details** or **HSN & tax breakup** for more detail.
7. Scroll to **Purchase & payment breakup** for GST totals, other charges, original amount paid, payment method, note adjustments, and the remaining balance.
8. Review **Returns & supplier notes** when present.
9. Use **Back**, **×**, or **Escape** to leave details.

The view uses saved purchase values. Later product-price edits do not change old purchase rates. Original purchased quantities stay visible; returned quantities and note effects are shown separately. The purchase search and unfinished purchase draft remain available when you return.

## Step 19: See an item's suppliers and purchase rates

Use either route:

- In an open saved purchase, click the stock item's name.
- In **Products & stock**, select the item and click **Suppliers & purchase rates** near its stock summary.
- While entering a purchase, an existing stock line also has **Suppliers & purchase rates**.

Then:

1. Review **Suppliers & latest purchase rates** for each supplier's latest recorded rate and date.
2. Check the unit, GST-included/GST-extra basis, and discount before comparing rates. Different units and GST bases are listed separately.
3. Use the after-discount, before-GST rate as additional context.
4. Scroll to **Every purchase of this item** for previous quantities, rates, dates, bill references, and returns.
5. Click **Open purchase** to see the bill behind a rate.
6. Use **Back** or **Escape** to return through the pages. **×** closes the details browser.

These are historical purchase rates, not current supplier quotations. Stock items are linked by their saved identity; a similarly named freight/service line does not become that item's supplier history. Back navigation preserves the previous details page's scroll position and unfinished product edits.

## Step 20: Return stock to a supplier

1. Open **Purchases → Returns & notes → Return stock**.
2. Select the **Original purchase**.
3. Choose the **Document date**. It must not be before the purchase or in the future.
4. Enter quantities going back to the supplier. Leave other items at zero.
5. Check the returnable quantities and estimated return total.
6. Enter a reason, such as damaged goods or a wrong item.
7. Click **Post return & debit note**.
8. Check the saved note and the updated stock/balance.

This creates an internal return debit note, removes the returned stock, and reduces the supplier balance. Return quantity is limited by the unreturned quantity on that purchase and by current stock. Freight/service lines are not stock-return lines.

## Step 21: Record supplier credit/debit notes and review returns

**When a credit note arrives for a return:**

1. Open **Purchases → Returns & notes → Supplier credit / debit**.
2. Select the original purchase and **Credit note from supplier**.
3. Under **Match to an existing return**, select the corresponding uncredited return.
4. Enter the supplier document number and date; the date cannot be earlier than the linked return.
5. Check the amounts copied from the return, enter/check the reason, and click **Record supplier note**.

A matched credit acknowledges the existing return. It does not remove stock or reduce the balance a second time. The pending-credit count updates when the return is matched.

**For a separate amount adjustment:**

1. Select the original purchase and choose **Credit note from supplier** or **Debit note from supplier**.
2. For a standalone credit, leave **No linked return · amount adjustment** selected.
3. Enter the supplier's document number, date, taxable/net amount, GST amounts, and reason.
4. Check the total and click **Record supplier note**.

A standalone supplier credit reduces the amount due; a supplier debit increases it. Neither moves stock. Enter the amounts from the supplier document; the app checks permitted amounts and tax splits.

To review notes, use the **Supplier notes** list on the left, search by supplier/document, select a note, and inspect its purchase reference, reason, balance effect, and returned items. Use **Refresh** to reload.

Internal return notes do not change the GST summary until the supplier credit is recorded. This screen does not post later supplier cash payments or cash refunds.

## Step 22: Find or add a customer while billing

1. Open **Sales & billing → New bill**.
2. Enter the customer's **Phone number**. A ten-digit number is treated as an Indian number; use `+` and the country code for an international number.
3. If the customer exists, check the fetched name and balance.
4. If more than one saved customer matches, choose the correct one.
5. For a new customer, enter their name. Customer details save with the bill.
6. Expand **More customer options** if you need to look up the number again, refresh the balance, or enter optional GSTIN when GST is enabled. You can click **Save customer** or **Update customer** there before making a bill; otherwise, the details save with the bill.
7. Tick **Customer allows payment reminders on WhatsApp** only with the customer's permission.
8. Use **Change** to clear the selected customer and choose someone else; it does not remove the bill's item lines.

A fully paid walk-in bill can omit customer details. A bill leaving an unpaid balance needs the customer's name and valid phone number. There is no separate customer-addition page.

## Step 23: Add sale items and choose GST settings

1. In **Items to sell**, choose a saved item and click **+ Add**.
2. Enter quantity, selling **Price**, discount percentage, and applicable GST percentage.
3. Use **+ Add other item or service** for a manual non-stock line, and enter its name, unit, quantity, and price.
4. Use **×** to remove an unwanted draft line.
5. For a non-GST bill, turn **Apply GST** off. The bill then saves without GST, even for products with saved GST rates.
6. For a GST bill, turn **Apply GST** on, check item GST rates, and expand **GST settings** to check your business state and place of supply codes.
7. Select **Item prices include GST** if the entered selling prices already include it.
8. Add HSN/SAC as needed. A customer's GSTIN remains optional under **More customer options → Customer GSTIN (optional)**.
9. Check the calculated bill and payment figures before saving.

Only saved stock-item lines deduct stock. Manual lines do not. State codes are required when the bill charges GST; customer GSTIN is not made mandatory by that requirement. Turning GST off ignores customer GSTIN for this bill and preserves any GST details already saved on the customer.

## Step 24: Record payment and save a sale

1. Check **Collect today** in the payment panel.
2. Enter only new money actually received in **Received today**.
3. Choose **Cash**, **UPI**, **Card**, **Bank transfer**, or **Pay later**.
4. For **Pay later**, leave **Received today** at zero. Any selected existing customer credit can still be used.
5. If extra money is to be kept, enter the customer's name/phone and select **Keep extra for the next purchase**.
6. Review the result: **Fully paid**, **Customer still owes**, **Change to give back**, or **Customer credit left**.
7. Expand **Price & GST breakup** if you want to check the totals.
8. Click **Save bill** and wait for the saved confirmation.
9. Click **View bill** to inspect the saved result, or start the next bill.

Examples below assume a **₹500 bill with no old balance or existing credit**:

| Situation | What to enter | Result |
|---|---|---|
| Fully paid in cash | Cash; received ₹500 | Nothing remains unpaid. |
| Part payment | Cash; received ₹300; customer name/phone | Customer still owes ₹200. |
| Cash change | Cash; received ₹600; keep-extra option off | Give back ₹100. It is not saved as credit. |
| Extra kept for next visit | Received ₹600; keep-extra option on; customer name/phone | Customer credit left is **-₹100**. |
| Entire bill unpaid | Pay later; received ₹0; customer name/phone | Customer still owes ₹500. |

For UPI, Card, or Bank transfer, do not enter more than the amount to collect unless the extra is actually being retained as customer credit. Saving an empty bill or a bill with no positive total is blocked. Saving a stock-item sale reduces stock; an insufficient-stock error must be resolved before that bill can post.

## Step 25: Adjust an old balance and customer credit on a new bill

1. Enter the returning customer's phone number and check their saved balance.
2. Add the new bill's items.
3. Expand **Old balance & customer credit** in the payment panel.
4. Check whether to **Collect the old balance with this bill** and use the available customer credit. Both are selected by default when relevant.
5. Review the **Collect today** calculation.
6. Enter new money received now and save the bill.
7. Check the saved bill and old bill history for the adjustment and any cleared balance.

Example: **₹300 new bill + ₹200 old balance − ₹100 customer credit = ₹400 to collect**. Receiving ₹400 clears that selected balance.

Included unpaid bills are paid oldest first, followed by the new bill. Old balances are not added to the new bill's item value or stock quantities. Existing credit is shown as a negative deduction. If you leave the old balance out of collection, that debt still remains; it is not forgiven or deleted. If the app says the balance changed, use **Refresh balance**, review the new totals, and save again.

## Step 26: Receive money without making a new bill

1. In **Sales & billing → New bill**, look up the customer by phone.
2. Click **Receive money**. This opens **More customer options → Receive money without a new bill**.
3. Enter **Received now** and the payment method.
4. If appropriate, select **Use customer credit to pay the old balance**.
5. Review the preview showing the old balance paid, the amount still due, and any extra kept for a future purchase.
6. Click **Save payment**. If no new money is entered and existing credit covers an old balance, the action can appear as **Use customer credit**.
7. Check **Past bills & payments** for the payment and affected bills.

This clears old dues oldest first and retains extra money as customer credit. It does not create a new sales invoice or move stock. Do not create a dummy item/bill just to record an old-balance payment.

## Step 27: View sales history, payment breakup, and credit adjustments

1. Open **Sales & billing → Past bills & payments**. For one matched customer, **Past bills** on their customer card filters their records by phone.
2. Search by customer, phone, bill, or payment number.
3. Click a bill row to open its complete saved details.
4. Review items, quantities, prices, discount/GST, payments, customer credit used, and **Still to pay**.
5. Expand item, GST/billing, or receipt sections for additional recorded information.
6. Review **Money saved for the next purchase**, **Money used on other bills**, and **How this bill was paid** when present.
7. Follow **Open bill** links to see the source of credit or the bill where it was used.
8. Review payment status and **Paid on** dates to see when a balance was cleared.
9. In history, expand **Payments & customer credit** for received-money and allocation records, and **Old balances & WhatsApp reminders** for unpaid/cleared records.
10. Use **Back to bills** or **Escape** to close details. Your unfinished new bill and history search remain available.

Customer credit already paid in advance is different from an unpaid balance. The unpaid records in reminder history track money still owed; they are not statutory GST credit notes.

## Step 28: WhatsApp invoice delivery (optional)

1. EngineerSquare manages the Meta WhatsApp sender and its credentials centrally. Customer installations do not need a phone number ID or access token.
2. In **Sales & billing**, enter the customer's phone and select **Customer allows invoices and payment updates on WhatsApp** only after the customer opts in.
3. After the invoice is saved, HisabERP sends an approved invoice template with the PDF attached. The customer must be attached to a saved customer record.
4. The computer needs an active HisabERP installation and internet access. Meta must approve the document-header invoice template before delivery works.

WhatsApp requires internet access and may have Meta charges. Invoice and contact details are sent through EngineerSquare's service to Meta. A successful API response confirms acceptance by Meta, not final delivery.

## Step 29: Review or send customer payment reminders

1. Confirm WhatsApp settings using [Step 28](#step-28-configure-whatsapp-settings-optional).
2. In the customer card, confirm that the customer allowed WhatsApp payment reminders.
3. Save an unpaid sale normally. The app attempts the configured notification after saving when consent is present.
4. Open **Past bills & payments → Old balances & WhatsApp reminders**.
5. Check the WhatsApp status and any error message.
6. If the balance is still unpaid and the customer has consented, use **Send reminder** when enabled. Correct the settings or recorded error before retrying a failed request.
7. Record payment through the normal bill/payment workflow. When the balance clears, its record shows the cleared status and cannot send another unpaid-balance reminder.

A successful API request is not proof that the customer received or read the message. An unpaid bill is saved even if its notification fails; check history instead of creating a duplicate bill to retry a message.

## Step 30: Record a business expense

1. Open **Expenses**.
2. Choose a category:

   - **Freight / transport**
   - **Employee salaries**
   - **Gifts**
   - **Rent**
   - **Utilities**
   - **Repairs & maintenance**
   - **Office supplies**
   - **Travel**
   - **Other**
3. Enter **Paid to / employee name**.
4. Enter **Amount paid** and the actual **Payment date**. The amount must be greater than zero with at most two decimal places, and the date cannot be in the future.
5. Enter **Purpose / salary period**, such as a delivery reference, salary month, or gift purpose.
6. Choose **Paid through**: Cash, UPI, Bank transfer, or Card.
7. Optionally enter a **Receipt / transaction reference**.
8. Click **Record expense** and check the saved entry.

For example, record an employee's paid salary under **Employee salaries** with the employee name and salary period. Record purchased gifts under **Gifts**.

These entries record money already paid; they do not send money, run payroll, or calculate GST input credit. Stock purchases belong in **Purchases**. Do not record the same freight cost both on a purchase bill and again as a separate expense.

## Step 31: Search, inspect, or void an expense

1. In **Expenses**, use the history search for payee, category, reference, or purpose.
2. Choose **This month** or **All time**.
3. Choose **Recorded**, **Voided**, or **All entries**.
4. Select an entry to see its purpose, payment details, and state.
5. For an incorrect recorded expense, enter a **Reason for voiding this entry** and click **Void expense**.
6. If a corrected expense is needed, record it as a new entry.
7. Use **Refresh** to reload the list.

Voiding retains the original record and reason but removes the amount from expense totals. The top expense, freight, and salary cards show the current month's non-voided totals, even when you browse **All time** in the history list.

## Step 32: Use Overview and select a date range

1. Open **Overview**.
2. Use the calendar icons in **From** and **To** to choose the period.
3. Click **Apply dates**. Both selected dates are included.
4. Click **This financial year** to restore the financial-year range configured in Business settings.
5. Review Sales, **Customer se lena hai**, Purchases, **Supplier ko dena hai**, Business expenses, and Supplier credit.
6. Click **Business expenses** to open the Expenses page.
7. Use **Quick actions** for a new sale, new purchase, product management, or supplier management.
8. Review **Stock to watch** and **Recent activity**; use **View stock** or **Reports** to open those pages.
9. Click **Refresh** to reload data while keeping the chosen date range.

Sales, purchase activity, expenses, and the invoices used for customer dues follow the selected period. Customer dues show what is still unpaid now on those invoices; choosing an old period does not reconstruct the balance at that past date. Supplier balances and stock alerts show current values across saved documents; they are not limited to the Overview dates. Changing an Overview date range does not change the footer ticker's current-stock alerts.

## Step 33: Read Accounts & reports

1. Open **Accounts & reports**.
2. Choose **This month**, **This financial year**, or **All time**. Use Overview if you need a custom From/To range.
3. Review sales billed, collections, **Customer se lena hai**, and current customer advance held.
4. Review purchases billed, amounts paid on purchase invoices, **Supplier ko dena hai**, and supplier credit available.
5. Review business expenses and **Recorded cash movement**.
6. Scroll to **GST summary**, **Inventory snapshot**, and recent activity for further detail.
7. Click **Refresh** to reload the report.

Interpret the figures this way:

- Receipt collections follow when money was received. Applying an existing customer advance is not counted as receiving that cash again.
- Supplier balances, available supplier/customer credit, and the inventory snapshot show current values; activity and relevant invoice figures use the report period.
- Customer dues are the current unpaid amounts on the period's invoices, rather than a historical end-of-period balance.
- Inventory value is an estimate using each active item's current quantity and latest purchase price.
- Recorded cash movement is recorded collections minus recorded purchase payments and expenses. It is not a profit calculation.
- GST figures are an invoice/note summary and an indicative comparison, not a filed GST return.

## Step 34: Create a manual backup

1. Open **System settings → Backup settings**.
2. Confirm the backup folder is available and your plan values are valid.
3. Click **Back up now**.
4. Wait for the success message and note the created file's location.
5. Keep a separate copy when preparing for a major import, restore, computer move, or update.

A database backup preserves saved business records, including payments, credit adjustments, stock, supplier notes, and expenses. It does not save unfinished forms. Backup plans, owner credentials, license files, and machine-specific integration settings must be handled separately when moving computers.

## Step 35: Restore a HisabERP database backup

1. Sign in to the target installation with the owner account and an active editing license.
2. Save or finish current work and create a fresh manual backup first.
3. Configure a valid backup folder/plan in **Backup settings**; the restore needs that location for its safety copy.
4. Open **System settings → Restore & import**.
5. Click **Choose backup file…** and select the intended HisabERP database backup.
6. Check that it is the correct business and backup before clicking **Restore selected backup**.
7. Wait for completion. The app creates a safety copy and replaces the current business database with the selected backup.
8. Review Overview and the relevant histories after the app reloads them.

Restore replaces the current business data; it does not merge two databases. Unfinished forms are not part of a backup, so complete them before restoring. Restore is blocked by an expired/read-only license.

## Step 36: Import data from CSV (optional)

Use this for migration from another application. For another HisabERP installation, use database backup/restore instead.

1. Make a backup and choose the date at which the imported business opening position should start.
2. Open **System settings → Restore & import → Import CSV data by module**.
3. Choose one folder for the templates and completed CSV files.
4. Select a module: **Products & stock**, **Customers & suppliers**, **Sales & billing**, or **Purchases**.
5. Click **Download CSV template**.
6. Fill the generated files using their exact headers and required references. Use ISO dates, such as `2026-11-01`, and a dot for decimal values, such as `125.50`.
7. Select the matching module and click **Import CSV**.
8. Check the completion/error message and inspect the imported records.
9. Repeat for the other required modules. Import Products & stock before sales or purchases that refer to item codes; import customer/supplier data before records that depend on those entries.

Each module can be imported only once. A module's validation failure rolls back that module's import; correct the files and retry. Successfully importing one module does not mean the other modules have been imported.

Use opening stock at the migration cutoff. Importing historical stock movements on top of the same opening quantities can count stock twice. CSV templates cover the supported migration modules; they are not a general export of all current business data.

## Step 37: Check or renew your license

1. Open **System settings → License & recovery**.
2. Review the license message and installation ID.
3. Send the installation ID to support when requesting renewal.
4. Click **Import or renew signed license** and select the renewed file.
5. Confirm the updated license message.

If this device is paired to a desktop, renew the license on that desktop and choose **Refresh desktop license** or reconnect on the phone. No separate phone renewal file is needed.

The app shows an expiry warning near expiry. An expired valid license permits viewing existing records and making backups, but blocks business changes, restore, and imports. You can also import a renewed license from the login screen. Renewals must match the installation ID; editing a license file yourself will not renew it.

## Step 38: Reset a forgotten owner password

1. Contact HisabERP support with the installation ID so ownership can be verified.
2. Obtain a signed owner recovery file for that installation.
3. On the login screen, expand **Reset password (old password not required)** and click **Select recovery file**. If already signed in, use **System settings → License & recovery → Select signed recovery file**.
4. Select the support-provided file and check the verification message.
5. Enter the new 10-digit mobile number without a country code, new password, and password confirmation. The old password is not required.
6. Click **Reset owner sign-in** on the login screen, or **Reset owner credentials** in License & recovery.
7. Sign in using the new mobile number and password; the mobile number is filled in automatically.

Use a 10-digit mobile number without the country code and a password of at least eight characters. A recovery file is single-use and expires; request a new file if it is no longer accepted. Resetting credentials changes the sign-in only, not the business records.

## Step 39: Move HisabERP to another computer

1. On the old computer, save your work and create a current database backup.
2. Copy that backup to a safe location available on the new computer.
3. Install/open HisabERP on the new computer and note its installation ID.
4. Ask support for the license/transfer file appropriate to the new installation.
5. Activate it and set the owner sign-in using a support-provided recovery file.
6. Configure the new computer's backup folder and plan.
7. Restore the business backup using [Step 35](#step-35-restore-a-hisaberp-database-backup).
8. Check product stock, customers, suppliers, bills, balances, and recent payments.
9. Reconfigure WhatsApp settings if you use the integration.

A business-database backup does not automatically transfer the old computer's owner sign-in, license activation, backup schedule, or WhatsApp token. Do not use CSV import merely to move an existing HisabERP business database.

## Step 40: Finish the day and log out

1. Save completed sales, purchases, product changes, and expenses.
2. Review unpaid customer balances, supplier dues, and low-stock alerts.
3. Check that payment/credit adjustments are recorded against the correct customer and bills.
4. Create a manual backup when required by your routine and check its success message.
5. Click **Log out** below your account name in the left sidebar.
6. Confirm that the login screen appears.
7. Close the app when you are finished.

Logout clears sign-in and recovery fields and stops the ticker while signed out. Unfinished business forms stay in memory for the owner to resume after signing in again **only while the app remains open**. Logging out is not a Save action. Save important work before closing the app; do not rely on an unfinished form being available after reopening.

## Common problems and what to do

| What you see | What to check |
|---|---|
| **Save bill** is disabled | Add an item and a price so the bill has a positive total. |
| Customer name is not fetched | Check the complete phone number, use the country code for international numbers, and try **Look up number again**. If multiple records match, choose one. |
| A GST state-code error on a sale | If charging GST, enter both two-digit codes under **GST settings**. For a non-GST sale, turn **Apply GST** off. Customer GSTIN is optional. |
| A customer GSTIN error | Correct or clear the optional GSTIN. When GST is off, it is ignored for the bill. |
| Purchase will not save without state codes | The current purchase form requires both two-digit state codes, even for a zero-GST purchase. |
| Not enough stock for a sale or return | Verify the item/unit and recorded purchases, previous sales/returns, and physical stock. Record missing real transactions or a justified stock-count adjustment. |
| An item code already exists | Use the existing item, restore an archived one, or use a different code for a genuinely different item. |
| A balance-changed message | Use **Refresh balance**, review the current debt/credit and new payment preview, then save again. |
| An old bill still shows money due | Open its payment details. Check whether the old balance was included in the payment and whether enough money/credit was available. |
| Cash received is greater than the bill | Return the displayed change, or deliberately retain the extra with **Keep extra for the next purchase** and customer details. |
| No supplier-rate history for an item | Check that it was a saved stock-item line on a purchase. Manual freight/service lines and opening stock do not create supplier purchase-rate records. |
| No low-stock ticker | Set a positive reorder level; check that the item is active and at or below that level. |
| A report differs from Overview | Check each page's selected period and whether the figure is period activity or a current balance/stock snapshot. |
| WhatsApp fails | Check consent, the integration settings, approved template, and recorded error. The bill may already be saved; do not duplicate it to retry a notification. |
| A backup fails | Check folder/drive availability, write access, and plan values. Use a folder separate from the live database folder. |
| Editing/import/restore is blocked | Check the license status and import a matching renewal when required. |

## Current feature limits

This guide covers controls currently available in the desktop app. Do not look for an unimplemented action to complete a workflow:

- Customer entry is inside **Sales & billing**, not a separate customer-addition page.
- Viewing a saved bill is supported; invoice printing, PDF generation, and general report export are not currently exposed as actions.
- Saved sales/purchase detail views are read-only; they do not provide an edit/delete-posted-invoice action.
- Supplier return and credit/debit notes are supported; later supplier-payment entry and cash-refund posting are not currently available through those notes.
- Expenses record completed payments, not unpaid expense bills, payroll processing, or bank transfers.
- Accounts & reports is not a full cash/bank book, statutory GST filing tool, or complete profit/costing system.
- The current sales screen does not expose a customer sales-return or statutory customer credit-note workflow.
- There is one local owner sign-in. Additional staff accounts and role-based permissions are not currently exposed.

For development/build instructions and the developer-only license issuer, see [README.md](README.md).
