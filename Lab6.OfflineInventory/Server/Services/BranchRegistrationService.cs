
using Microsoft.Data.SqlClient;
using Lab6.Shared.DTOs;
using Lab6.Server.Repositories;

namespace Lab6.Server.Services
{
    public class BranchRegistrationService
    {
        private readonly BranchRepository _branchRepository;

        public BranchRegistrationService()
        {
            _branchRepository = new BranchRepository();
        }

        public RegisterBranchResponse RegisterBranch(
            RegisterBranchRequest request)
        {
            // Kiem tra du lieu dau vao
            if (request == null ||
                string.IsNullOrWhiteSpace(request.BranchId) ||
                string.IsNullOrWhiteSpace(request.BranchName))
            {
                return new RegisterBranchResponse
                {
                    Success = false,
                    Message = "Ma chi nhanh va ten chi nhanh khong duoc de trong."
                };
            }

            string branchId = request.BranchId.Trim();
            string branchName = request.BranchName.Trim();

            // Kiem tra chi nhanh da ton tai
            var branch = _branchRepository.GetBranchById(branchId);

            if (branch.HasValue)
            {
                return CheckExistingBranch(
                    branch.Value.BranchName,
                    branchName
                );
            }

            try
            {
                // Neu chua ton tai thi them moi
                _branchRepository.AddBranch(branchId, branchName);

                return new RegisterBranchResponse
                {
                    Success = true,
                    Message = "Dang ky chi nhanh thanh cong."
                };
            }
            catch (SqlException ex) when (
                ex.Number == 2627 || ex.Number == 2601)
            {
                // Xu ly truong hop hai Client dang ky cung ma dong thoi
                var existingBranch =
                    _branchRepository.GetBranchById(branchId);

                if (existingBranch.HasValue)
                {
                    return CheckExistingBranch(
                        existingBranch.Value.BranchName,
                        branchName
                    );
                }

                return new RegisterBranchResponse
                {
                    Success = false,
                    Message = "Ma chi nhanh da ton tai."
                };
            }
        }

        private RegisterBranchResponse CheckExistingBranch(
            string existingName,
            string newName)
        {
            if (string.Equals(
                existingName,
                newName,
                StringComparison.OrdinalIgnoreCase))
            {
                return new RegisterBranchResponse
                {
                    Success = true,
                    Message = "Chi nhanh da duoc dang ky truoc do."
                };
            }

            return new RegisterBranchResponse
            {
                Success = false,
                Message = "Ma chi nhanh da ton tai voi ten khac."
            };
        }
    }
}
