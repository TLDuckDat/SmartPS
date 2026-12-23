import { Api } from '../../api/api';
import { hasActiveShift } from '../../api/functions';
import { AppError, toAppError } from '../../core/http/app-error';

export async function ticketShiftError(api: Api): Promise<AppError | null> {
  try {
    return (await api.invoke(hasActiveShift))
      ? null
      : { status: 400, code: 'Shift.Required', fields: {} };
  } catch (error) {
    return toAppError(error);
  }
}
