using Microsoft.Data.SqlClient;
using System.Data;

namespace PortalMicroService.Services.v1
{
    public interface IBankService
    {
        Task<List<DTO.Response.v1.BankList>> GetBanks(string type);
    }
    public class BankService(
        IConfiguration configuration,
        ILogger<BankService> logger
        ):IBankService
    {
        private readonly ILogger<BankService> _logger = logger;
        private readonly string _conString = configuration["ConnectionStrings:Portal"]!;
        public async Task<List<DTO.Response.v1.BankList>> GetBanks(string type)
        {
            List<DTO.Response.v1.BankList> banks = new();
            string query = @"SELECT FTBankCode, FTBankName 
                            FROM master_ftbankcodes 
                            Where Deleted != 1 
                            AND (case 
                                    when @type = 'INSTAPAY' then FTIPParticipant
                                    when @type = 'PESONET' then FTPNParticipant    
                                end)  = 1
         
                            ORDER BY FTBankName";
            try
            {
                using SqlConnection con = new(_conString);
                using SqlCommand cmd = new(query, con);
                cmd.CommandType = CommandType.Text;
                cmd.Parameters.AddWithValue("@type", type);
                await con.OpenAsync();
                using SqlDataReader reader = await cmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    banks.Add(new DTO.Response.v1.BankList
                    {
                        BankCode = reader["FTBankCode"].ToString()!,
                        BankName = reader["FTBankName"].ToString()!
                    });
                }
                _logger.LogInformation("Successfully retrieved bank list.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving the bank list.");
                throw;
            }
            return banks;
        }   

    }
}
