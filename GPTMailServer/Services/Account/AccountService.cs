using System.Reflection.Metadata.Ecma335;
using GPTMailServer.Data.Repo;
using GPTMailServer.Models;
using GPTMailServer.Models.ViewModel;
using GPTMailServer.Services.Send;
using Microsoft.AspNetCore.Mvc;
using MimeKit;
using Org.BouncyCastle.Asn1.Ocsp;
using static GPTMailServer.Models.Helper;
using static GPTMailServer.Models.MailDbModel;
using static GPTMailServer.Models.ViewModel.AccountViewModel;

namespace GPTMailServer.Services.Account
{
    public class AccountService
    {
        private readonly AccountDB _accountDB;
        private readonly Encryption _encryption;
        private readonly SendMail _sendMail;
        public AccountService(AccountDB accountDB, Encryption encryption, SendMail sendMail)
        {
            _accountDB = accountDB;
            _encryption = encryption;
            _sendMail = sendMail;
        }

        public async Task<string> getDomain()
        {
            var result = await _accountDB.getDomain();
            return result;
        }
        public async Task<DataResult> CreateMailUser(RegisterViewModel email)
        {
            //Convert model RegisterViewModel to MailUser
            DataResult result = new DataResult();
            var Salt = Guid.NewGuid().ToString();
            var mailuser = new MailUser
            {
                fullname = email.FullName,
                gender = email.Gender,
                dateofbirth = email.DateOfBirth,
                mobileno = email.MobileNo,
                recoveryemail = null,
                emailaddress = email.EmailAddress,
                salt = Salt,
                passwordhash = _encryption.HashPassword(email.PasswordHash, Salt),
                isactive = true,
                isdelete = false
            };
            
            result = await _accountDB.CreateMailUser(mailuser);
            return result;
        }

        public async Task<DataResult<dynamic>> Login(User email)
        { 
            dynamic result = new DataResult<dynamic>();
            var mailUserResult = await _accountDB.GetMailUser(email.EmailAddress, email.Password);
            if (!mailUserResult.IsSuccess)
            {
                result.IsSuccess = false;
                result.Message = mailUserResult.Message;
                return result;
            }

            return mailUserResult;
        }

        public async Task<long> GetMailUserId(string email)
        {
            var result = await _accountDB.GetUserData(email);
            if (result.MailUserId == null)
            {
                return 0;
            }
            var mailUserId = result.MailUserId;
            return (long)mailUserId;
        }
        public async Task<bool> isValidEmail(string email)
        {
            var result = await _accountDB.IsEmailRegistered(email);
            if (result == false)
            {
                return false;
            }
            else
            {
                return true;
            }
        }

        public async Task<List<InBoxViewModel>> GetInbox(long mailUserId)
        {
            var result = await _accountDB.GetInbox(mailUserId);
            return result;
        }

        public async Task<List<InBoxViewModel>> GetTrashbox(long mailUserId)
        {
            var result = await _accountDB.GetTrashbox(mailUserId);
            return result;
        }
        public async Task<List<SentBoxViewModel>> GetSentbox(long mailUserId)
        {
            var result = await _accountDB.GetSentBox(mailUserId);
            return result;
        }
        public async Task<List<InBoxViewModel>> GetStarredBox(long mailUserId)
        {
            var result = await _accountDB.GetStarredBox(mailUserId);
            return result;
        }

        // Each method below is responsible for a specific action on the email
        public async Task<bool> MarkEmailAsRead(long emailId)
        {
            var result = await _accountDB.MarkEmailAsRead(emailId);
            return result;
        }
        public async Task<bool> moveTrash(String MessageId)
        {
            var result = await _accountDB.TrashEmail(MessageId);
            return result;
        }
        public async Task<bool> moveToInbox(string MessageId)
        {
            var result = await _accountDB.MovetoInbox(MessageId);
            return result;
        }
        public async Task<bool> MarkEmailAsStarred(string emailId)
        {
            var result = await _accountDB.MarkEmailAsStarred(emailId);
            return result;
        }
        public async Task<bool> MarkEmailAsImportant(long emailId)
        {
            var result = await _accountDB.MarkEmailAsImportant(emailId);
            return result;
        }
        public async Task<bool> DeleteEmail(string MessageId)
        {
            var result = await _accountDB.DeleteEmail(MessageId);
            return result;
        }
        public async Task<InBoxViewModel> GetEmailDetails(string MessageId, long userId)
        {
            var result = await _accountDB.GetEmailDetail(MessageId, userId);
            return result;
        }
        public async Task<unreadEmailCount> GetUnreadEmailCount(long mailUserId)
        {
            var result = await _accountDB.GetUnreadCountAsync(mailUserId);
            return result;
        }

        public async Task<bool> SendEmailAsyc(ComposeViewModel emailData)
        {
            var dynamicMailRequest = new DynamicMailRequest
            {
                Sender = emailData.Sender,
                SenderName = emailData.SenderName,
                Recipient = emailData.To,
                ccRecipient = emailData.Cc,
                bccRecipient = emailData.Bcc,
                Subject = emailData.Subject,
                Body = emailData.Body,
                Attachments = emailData.Attachments
            };
            var result = await _sendMail.SendDynamicEmailAsyc(dynamicMailRequest);
            if (result.IsSuccess == true)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        public async Task<SentBoxViewModel> GetSentboxDetails(string messageid, string email)
        {
			if (string.IsNullOrWhiteSpace(messageid))
			{
				throw new ArgumentException("Message ID cannot be empty", nameof(messageid));
			}
			if (string.IsNullOrWhiteSpace(email))
			{
				throw new ArgumentException("Email cannot be empty", nameof(email));
			}

			var userData = await _accountDB.GetUserData(email);
			if (userData?.MailUserId == null)
			{
				throw new KeyNotFoundException($"User with email {email} not found or has no MailUserId");
			}

			var result = await _accountDB.GetSendMessage(messageid, userData.MailUserId.Value);
			return result;
        }
        public async Task<FileStreamResult> GetAttachment(string messageid, string filename, string email )
        {
            var result = await _accountDB.GetUserData(email);
            if (result.MailUserId == null)
            {
                throw new KeyNotFoundException($"User with email {email} not found or has no MailUserId");
            }
            var fileresult = await _accountDB.GetAttachment(messageid, filename, result.MailUserId.Value);
            return fileresult;
        }

    }
}
