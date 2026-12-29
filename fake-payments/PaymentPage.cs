using System.Globalization;
using System.Text.Encodings.Web;

namespace FakePayments;

/// <summary>What the customer sees. It asks for no card, so nobody can type in a real one.</summary>
public static class PaymentPage
{
    public static string Write(Payment payment, bool wasDeclined)
    {
        var amount = payment.Amount.ToString("$#,##0.00", CultureInfo.InvariantCulture);
        var back = $"""<p><a href="{HtmlEncoder.Default.Encode(payment.ReturnUrl)}">Back to the shop</a></p>""";
        var content = payment.State switch
        {
            PaymentState.Paid => $"""<p role="status">This payment is paid.</p>{back}""",
            PaymentState.Closed => $"""<p role="status">This payment has ended. Nothing was paid.</p>{back}""",
            _ => $"""
                  {(wasDeclined ? """<p role="alert">The payment was declined. You can try again.</p>""" : "")}
                  <form method="post">
                    <button name="action" value="pay">Pay {amount}</button>
                    <button name="action" value="decline" class="other">Decline</button>
                    <button name="action" value="leave" class="link">Back to the shop</button>
                  </form>
                  """
        };

        return $$"""
                 <!doctype html>
                 <html lang="en">
                 <head>
                   <meta charset="utf-8">
                   <meta name="viewport" content="width=device-width, initial-scale=1">
                   <title>Test payment</title>
                   <style>
                     :root { color-scheme: light dark; font: 1rem/1.5 system-ui, sans-serif; }
                     body { max-width: 24rem; margin: 10vh auto; padding: 0 1rem; }
                     .test { padding: .75rem 1rem; border: 2px dashed; border-radius: .5rem; }
                     .sum { display: flex; justify-content: space-between; font-size: 1.25rem; }
                     form { display: grid; gap: .75rem; }
                     button { padding: .75rem; border: 1px solid #1f5fbf; border-radius: .5rem; background: #1f5fbf; color: #fff; font: inherit; cursor: pointer; }
                     .other { background: none; color: inherit; border-color: currentColor; }
                     .link { background: none; color: inherit; border: 0; text-decoration: underline; }
                   </style>
                 </head>
                 <body>
                   <h1>Test payment</h1>
                   <p class="test">This is a test. No real money moves.</p>
                   <p class="sum"><span>Shop</span><strong>{{amount}}</strong></p>
                   {{content}}
                 </body>
                 </html>
                 """;
    }
}
