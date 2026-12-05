using System.Threading.Tasks;
using ThreeDPrintStore.Models;

namespace ThreeDPrintStore.Services
{
    public interface IEmailService
    {
        public Task SendEmailAsync(PrintRequest request, PrintQuote quote, string stripeCheckoutUrl); //SendQuoteEmailAsync
        public Task SendSubmissionConfirmationAsync(PrintRequest request);
        public Task SendSubmissionNotificationAsync(PrintRequest request);
        public Task SendOrderStatusNotificationAsync(Order order, OrderStatus status);
    }
}
